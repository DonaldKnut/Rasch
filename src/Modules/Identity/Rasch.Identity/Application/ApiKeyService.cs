using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rasch.Identity.Contracts;
using Rasch.Identity.Domain;
using Rasch.Identity.Persistence;
using Rasch.Identity.Security;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Results;

namespace Rasch.Identity.Application;

internal sealed class ApiKeyService
{
    private readonly IdentityDbContext _db;
    private readonly IBusinessDirectory _businesses;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;
    private readonly RaschIdentityOptions _options;
    private readonly PlatformEnvironment _environment;

    public ApiKeyService(
        IdentityDbContext db,
        IBusinessDirectory businesses,
        TimeProvider timeProvider,
        IRequestContext request,
        IOptions<RaschIdentityOptions> options,
        IOptions<PlatformOptions> platform)
    {
        _db = db;
        _businesses = businesses;
        _timeProvider = timeProvider;
        _request = request;
        _options = options.Value;
        _environment = platform.Value.Environment;
    }

    /// <summary>
    /// Scopes must be API-key-grantable and held by the creating user, so a key can never exceed its creator's authority.
    /// Production keys additionally require a verified (Active) business.
    /// </summary>
    public async Task<Result<CreatedApiKeyResponse>> CreateAsync(Guid businessId, Guid userId, CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > ApiKey.MaxNameLength)
        {
            return Result.Failure<CreatedApiKeyResponse>(IdentityErrors.InvalidRequest("Name is required and must be at most 100 characters."));
        }

        if (request.Scopes is null || request.Scopes.Count == 0)
        {
            return Result.Failure<CreatedApiKeyResponse>(IdentityErrors.InvalidRequest("At least one scope is required."));
        }

        BusinessSummaryDto? business = await _businesses.GetBusinessAsync(businessId, cancellationToken);
        if (business is null)
        {
            return Result.Failure<CreatedApiKeyResponse>(MerchantErrors.BusinessNotFound(businessId));
        }

        if (_environment == PlatformEnvironment.Production && business.Status != BusinessStatus.Active)
        {
            return Result.Failure<CreatedApiKeyResponse>(IdentityErrors.BusinessNotActive);
        }

        IReadOnlySet<string> creatorPermissions = MerchantRoles.PermissionsOf(await _businesses.GetMemberRoleAsync(businessId, userId, cancellationToken));
        foreach (string scope in request.Scopes)
        {
            if (!Permissions.ApiKeyGrantable.Contains(scope) || !creatorPermissions.Contains(scope))
            {
                return Result.Failure<CreatedApiKeyResponse>(IdentityErrors.ScopeNotAllowed(scope));
            }
        }

        int activeKeys = await _db.ApiKeys.CountAsync(k => k.BusinessId == businessId && k.RevokedAt == null, cancellationToken);
        if (activeKeys >= _options.MaxActiveApiKeysPerBusiness)
        {
            return Result.Failure<CreatedApiKeyResponse>(IdentityErrors.ApiKeyLimitReached(_options.MaxActiveApiKeysPerBusiness));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string secret = SecretTokens.Generate(_environment == PlatformEnvironment.Production ? SecretTokens.LiveKeyPrefix : SecretTokens.TestKeyPrefix);
        var key = ApiKey.Create(businessId, name, secret, _environment.ToString(), request.Scopes, userId, now, SecretTokens.Hash(secret));

        _db.ApiKeys.Add(key);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.api_key.created", AuditOutcome.Success, now, "api_key", key.Id.ToString(),
            new Dictionary<string, string?>
            {
                ["business_id"] = businessId.ToString(),
                ["scopes"] = string.Join(' ', key.Scopes),
                ["environment"] = key.Environment,
            }));
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new CreatedApiKeyResponse(key.Id, key.Name, secret, key.DisplayPrefix, key.Environment, key.Scopes, key.CreatedAt));
    }

    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(Guid businessId, CancellationToken cancellationToken)
    {
        List<ApiKey> keys = await _db.ApiKeys.AsNoTracking()
            .Where(k => k.BusinessId == businessId)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(cancellationToken);
        return keys.Select(ToDto).ToList();
    }

    public async Task<Result> RevokeAsync(Guid businessId, Guid keyId, Guid userId, CancellationToken cancellationToken)
    {
        ApiKey? key = await _db.ApiKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.BusinessId == businessId, cancellationToken);
        if (key is null)
        {
            return Result.Failure(IdentityErrors.ApiKeyNotFound(keyId));
        }

        if (!key.IsActive)
        {
            return Result.Success();
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        key.Revoke(userId, now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.api_key.revoked", AuditOutcome.Success, now, "api_key", key.Id.ToString(),
            new Dictionary<string, string?> { ["business_id"] = businessId.ToString() }));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private static ApiKeyDto ToDto(ApiKey key) =>
        new(key.Id, key.Name, key.DisplayPrefix, key.Environment, key.Scopes, key.CreatedAt, key.LastUsedAt, key.RevokedAt);
}

internal sealed class PlatformRoleService
{
    private readonly IdentityDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;

    public PlatformRoleService(IdentityDbContext db, TimeProvider timeProvider, IRequestContext request)
    {
        _db = db;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<Result> SetRoleAsync(Guid userId, string? role, CancellationToken cancellationToken)
    {
        if (role is not null && !PlatformRoles.IsDefined(role))
        {
            return Result.Failure(IdentityErrors.InvalidRole(role));
        }

        User? user = await _db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(IdentityErrors.UserNotFound(userId));
        }

        if (!user.IsMfaEnabled && role is not null)
        {
            return Result.Failure(IdentityErrors.MfaNotEnrolled);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string? previous = user.PlatformRole;
        user.SetPlatformRole(role, now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.platform_role.changed", AuditOutcome.Success, now, "user", user.Id.ToString(),
            new Dictionary<string, string?> { ["from"] = previous, ["to"] = role }));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal sealed class UserDirectory : IUserDirectory
{
    private readonly IdentityDbContext _db;

    public UserDirectory(IdentityDbContext db)
    {
        _db = db;
    }

    public Task<UserSummaryDto?> GetByIdAsync(Guid userId, CancellationToken cancellationToken) =>
        _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserSummaryDto(u.Id, u.Email, u.DisplayName, u.EmailVerifiedAt != null))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<UserSummaryDto?> GetByEmailAsync(string email, CancellationToken cancellationToken)
    {
        string? normalized = EmailAddress.Normalize(email);
        return normalized is null
            ? Task.FromResult<UserSummaryDto?>(null)
            : _db.Users.AsNoTracking()
                .Where(u => u.Email == normalized)
                .Select(u => new UserSummaryDto(u.Id, u.Email, u.DisplayName, u.EmailVerifiedAt != null))
                .SingleOrDefaultAsync(cancellationToken);
    }
}
