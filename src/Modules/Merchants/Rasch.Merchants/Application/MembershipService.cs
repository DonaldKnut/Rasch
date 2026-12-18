using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using Rasch.Identity.Contracts;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Email;
using Rasch.Merchants.Contracts;
using Rasch.Merchants.Domain;
using Rasch.Merchants.Persistence;
using Rasch.SharedKernel.Results;

namespace Rasch.Merchants.Application;

/// <summary>
/// Team management. Only owners may grant, change or remove the owner role, and every business keeps at least one
/// owner; role changes lock the business row so concurrent demotions cannot remove the last owner.
/// </summary>
internal sealed class MembershipService
{
    internal static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);
    private const string InvitationTokenPrefix = "inv_";

    private readonly MerchantsDbContext _db;
    private readonly IUserDirectory _users;
    private readonly IEmailSender _email;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;
    private readonly PlatformOptions _platform;

    public MembershipService(
        MerchantsDbContext db,
        IUserDirectory users,
        IEmailSender email,
        TimeProvider timeProvider,
        IRequestContext request,
        IOptions<PlatformOptions> platform)
    {
        _db = db;
        _users = users;
        _email = email;
        _timeProvider = timeProvider;
        _request = request;
        _platform = platform.Value;
    }

    public async Task<IReadOnlyList<MemberDto>> ListMembersAsync(Guid businessId, CancellationToken cancellationToken)
    {
        List<Membership> memberships = await _db.Memberships.AsNoTracking()
            .Where(m => m.BusinessId == businessId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        var members = new List<MemberDto>(memberships.Count);
        foreach (Membership membership in memberships)
        {
            UserSummaryDto? user = await _users.GetByIdAsync(membership.UserId, cancellationToken);
            members.Add(new MemberDto(membership.UserId, user?.Email, user?.DisplayName, membership.Role, membership.CreatedAt));
        }

        return members;
    }

    public async Task<Result<InvitationDto>> InviteAsync(Guid businessId, Guid actorId, InviteMemberRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? email = EmailAddress.Normalize(request.Email);
        if (email is null)
        {
            return Result.Failure<InvitationDto>(MerchantErrors.InvalidRequest("A valid email address is required."));
        }

        if (request.Role is null || !MerchantRoles.IsDefined(request.Role))
        {
            return Result.Failure<InvitationDto>(MerchantErrors.InvalidRequest($"Role must be one of: {string.Join(", ", MerchantRoles.All)}."));
        }

        Business? business = await _db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);
        if (business is null)
        {
            return Result.Failure<InvitationDto>(MerchantErrors.BusinessNotFound(businessId));
        }

        string? actorRole = await GetRoleAsync(businessId, actorId, cancellationToken);
        if (request.Role == MerchantRoles.Owner && actorRole != MerchantRoles.Owner)
        {
            return Result.Failure<InvitationDto>(MerchantErrors.OwnerOnly);
        }

        UserSummaryDto? existingUser = await _users.GetByEmailAsync(email, cancellationToken);
        if (existingUser is not null && await GetRoleAsync(businessId, existingUser.Id, cancellationToken) is not null)
        {
            return Result.Failure<InvitationDto>(MerchantErrors.AlreadyMember);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<Invitation> previous = await _db.Invitations
            .Where(i => i.BusinessId == businessId && i.Email == email && i.AcceptedAt == null && i.RevokedAt == null)
            .ToListAsync(cancellationToken);
        previous.ForEach(i => i.Revoke(now));

        string token = GenerateToken();
        var invitation = Invitation.Issue(businessId, email, request.Role, HashToken(token), actorId, now, InvitationLifetime);
        _db.Invitations.Add(invitation);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.invitation.created", AuditOutcome.Success, now, "business", businessId.ToString(),
            new Dictionary<string, string?> { ["invitation_id"] = invitation.Id.ToString(), ["role"] = request.Role }));
        await _db.SaveChangesAsync(cancellationToken);

        string link = $"{_platform.DashboardBaseUrl.TrimEnd('/')}/invitations/accept?token={Uri.EscapeDataString(token)}";
        await _email.SendAsync(
            new EmailMessage(
                email,
                $"You have been invited to join {business.TradingName ?? business.LegalName} on Rasch",
                $"""
                You have been invited to join {business.LegalName} on Rasch as {request.Role}.

                Accept the invitation (sign in or create an account with this email address first):
                {link}

                The invitation expires in 7 days. If you were not expecting it, ignore this message.
                """,
                "merchants.invitation"),
            cancellationToken);

        return Result.Success(ToDto(invitation));
    }

    public async Task<IReadOnlyList<InvitationDto>> ListPendingInvitationsAsync(Guid businessId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<Invitation> invitations = await _db.Invitations.AsNoTracking()
            .Where(i => i.BusinessId == businessId && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .OrderBy(i => i.CreatedAt)
            .ToListAsync(cancellationToken);
        return invitations.Select(ToDto).ToList();
    }

    public async Task<Result> RevokeInvitationAsync(Guid businessId, Guid invitationId, CancellationToken cancellationToken)
    {
        Invitation? invitation = await _db.Invitations.SingleOrDefaultAsync(i => i.Id == invitationId && i.BusinessId == businessId, cancellationToken);
        if (invitation is null)
        {
            return Result.Failure(MerchantErrors.InvitationInvalid);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        invitation.Revoke(now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.invitation.revoked", AuditOutcome.Success, now, "business", businessId.ToString(),
            new Dictionary<string, string?> { ["invitation_id"] = invitation.Id.ToString() }));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>Accepting requires a verified account whose email matches the invitation, so a leaked link alone is not enough.</summary>
    public async Task<Result<BusinessDto>> AcceptAsync(Guid userId, AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 200)
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvitationInvalid);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string hash = HashToken(request.Token.Trim());
        Invitation? invitation = await _db.Invitations.SingleOrDefaultAsync(i => i.TokenHash == hash, cancellationToken);
        if (invitation is null || !invitation.IsPendingAt(now))
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvitationInvalid);
        }

        UserSummaryDto? user = await _users.GetByIdAsync(userId, cancellationToken);
        if (user is null || !user.EmailVerified)
        {
            return Result.Failure<BusinessDto>(MerchantErrors.EmailNotVerified);
        }

        if (!string.Equals(user.Email, invitation.Email, StringComparison.Ordinal))
        {
            _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.invitation.email_mismatch", AuditOutcome.Denied, now, "business",
                invitation.BusinessId.ToString(), new Dictionary<string, string?> { ["invitation_id"] = invitation.Id.ToString() }));
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<BusinessDto>(MerchantErrors.InvitationEmailMismatch);
        }

        if (await GetRoleAsync(invitation.BusinessId, userId, cancellationToken) is not null)
        {
            return Result.Failure<BusinessDto>(MerchantErrors.AlreadyMember);
        }

        invitation.Accept(userId, now);
        _db.Memberships.Add(Membership.Create(invitation.BusinessId, userId, invitation.Role, now));
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.invitation.accepted", AuditOutcome.Success, now, "business", invitation.BusinessId.ToString(),
            new Dictionary<string, string?> { ["invitation_id"] = invitation.Id.ToString(), ["role"] = invitation.Role }));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: MerchantConstraintNames.MembershipUnique })
        {
            _db.ChangeTracker.Clear();
            return Result.Failure<BusinessDto>(MerchantErrors.AlreadyMember);
        }

        Business business = await _db.Businesses.AsNoTracking().SingleAsync(b => b.Id == invitation.BusinessId, cancellationToken);
        return Result.Success(BusinessService.ToDto(business, invitation.Role));
    }

    public Task<Result> ChangeRoleAsync(Guid businessId, Guid actorId, Guid targetUserId, ChangeMemberRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Role is null || !MerchantRoles.IsDefined(request.Role))
        {
            return Task.FromResult(Result.Failure(MerchantErrors.InvalidRequest($"Role must be one of: {string.Join(", ", MerchantRoles.All)}.")));
        }

        return MutateMembershipAsync(businessId, actorId, targetUserId, request.Role, cancellationToken);
    }

    public Task<Result> RemoveMemberAsync(Guid businessId, Guid actorId, Guid targetUserId, CancellationToken cancellationToken) =>
        MutateMembershipAsync(businessId, actorId, targetUserId, newRole: null, cancellationToken);

    /// <param name="newRole">The new role, or <c>null</c> to remove the member.</param>
    private async Task<Result> MutateMembershipAsync(Guid businessId, Guid actorId, Guid targetUserId, string? newRole, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        Business? business = await _db.Businesses
            .FromSql($"SELECT * FROM merchants.businesses WHERE id = {businessId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (business is null)
        {
            return Result.Failure(MerchantErrors.BusinessNotFound(businessId));
        }

        List<Membership> memberships = await _db.Memberships.Where(m => m.BusinessId == businessId).ToListAsync(cancellationToken);
        Membership? target = memberships.SingleOrDefault(m => m.UserId == targetUserId);
        if (target is null)
        {
            return Result.Failure(MerchantErrors.MemberNotFound(targetUserId));
        }

        string? actorRole = memberships.SingleOrDefault(m => m.UserId == actorId)?.Role;
        bool touchesOwner = target.Role == MerchantRoles.Owner || newRole == MerchantRoles.Owner;
        if (touchesOwner && actorRole != MerchantRoles.Owner)
        {
            return Result.Failure(MerchantErrors.OwnerOnly);
        }

        bool removesOwner = target.Role == MerchantRoles.Owner && newRole != MerchantRoles.Owner;
        if (removesOwner && memberships.Count(m => m.Role == MerchantRoles.Owner) == 1)
        {
            return Result.Failure(MerchantErrors.LastOwner);
        }

        if (newRole == target.Role)
        {
            return Result.Success();
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string? previousRole = target.Role;
        if (newRole is null)
        {
            _db.Memberships.Remove(target);
        }
        else
        {
            target.ChangeRole(newRole, now);
        }

        _db.AuditEntries.Add(AuditEntry.Create(_request, newRole is null ? "merchants.member.removed" : "merchants.member.role_changed",
            AuditOutcome.Success, now, "business", businessId.ToString(),
            new Dictionary<string, string?> { ["user_id"] = targetUserId.ToString(), ["from"] = previousRole, ["to"] = newRole }));
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private Task<string?> GetRoleAsync(Guid businessId, Guid userId, CancellationToken cancellationToken) =>
        _db.Memberships.AsNoTracking()
            .Where(m => m.BusinessId == businessId && m.UserId == userId)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(cancellationToken);

    private static InvitationDto ToDto(Invitation invitation) =>
        new(invitation.Id, invitation.Email, invitation.Role, invitation.CreatedAt, invitation.ExpiresAt);

    private static string GenerateToken() =>
        InvitationTokenPrefix + Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    internal static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
