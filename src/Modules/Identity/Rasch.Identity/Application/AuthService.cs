using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Rasch.Identity.Contracts;
using Rasch.Identity.Domain;
using Rasch.Identity.Persistence;
using Rasch.Identity.Security;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Email;
using Rasch.SharedKernel.Results;

namespace Rasch.Identity.Application;

/// <summary>
/// Registration, sign-in and second factor. Responses never reveal whether an email address is registered,
/// except after the correct password has been presented.
/// </summary>
internal sealed class AuthService
{
    public const string TotpProtectorPurpose = "Rasch.Identity.TotpSecret.v1";

    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "rasch-timing-equalisation-only");

    private readonly IdentityDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;
    private readonly IEmailSender _email;
    private readonly IDataProtector _totpProtector;
    private readonly RaschIdentityOptions _options;
    private readonly PlatformOptions _platform;

    public AuthService(
        IdentityDbContext db,
        TimeProvider timeProvider,
        IRequestContext request,
        IEmailSender email,
        IDataProtectionProvider dataProtection,
        IOptions<RaschIdentityOptions> options,
        IOptions<PlatformOptions> platform)
    {
        _db = db;
        _timeProvider = timeProvider;
        _request = request;
        _email = email;
        _totpProtector = dataProtection.CreateProtector(TotpProtectorPurpose);
        _options = options.Value;
        _platform = platform.Value;
    }

    public async Task<Result> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? email = EmailAddress.Normalize(request.Email);
        if (email is null)
        {
            return Result.Failure(IdentityErrors.InvalidRequest("A valid email address is required."));
        }

        string displayName = request.DisplayName?.Trim() ?? string.Empty;
        if (displayName.Length is 0 or > User.MaxDisplayNameLength)
        {
            return Result.Failure(IdentityErrors.InvalidRequest("Display name is required and must be at most 100 characters."));
        }

        Result passwordOk = PasswordPolicy.Validate(request.Password, email);
        if (passwordOk.IsFailure)
        {
            return passwordOk;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (await _db.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            await SendAsync(email, "Someone tried to create a Rasch account with your email",
                "An account already exists for this email address. If this was you, sign in or reset your password. If not, you can ignore this message.",
                "account_exists", cancellationToken);
            return Result.Success();
        }

        User user = User.Register(Guid.CreateVersion7(now), email, displayName, Hasher.HashPassword(null!, request.Password), now);
        string token = SecretTokens.Generate();
        _db.Users.Add(user);
        _db.UserTokens.Add(UserToken.Issue(user.Id, UserTokenPurpose.EmailVerification, SecretTokens.Hash(token), now, _options.EmailVerificationLifetime));
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.user.registered", AuditOutcome.Success, now, "user", user.Id.ToString(), actorIdOverride: user.Id.ToString()));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Concurrent registration of the same email: the other request won; respond identically.
            _db.ChangeTracker.Clear();
            return Result.Success();
        }

        await SendAsync(email, "Verify your email address",
            $"Confirm your email address to activate your Rasch account:\n\n{_platform.DashboardBaseUrl}/verify-email?token={token}\n\nThis link expires in {_options.EmailVerificationLifetime.TotalHours:0} hours.",
            "email_verification", cancellationToken);
        return Result.Success();
    }

    public async Task<Result> VerifyEmailAsync(string token, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        UserToken? stored = await FindUsableTokenAsync(token, UserTokenPurpose.EmailVerification, now, cancellationToken);
        if (stored is null)
        {
            return Result.Failure(IdentityErrors.InvalidToken);
        }

        User user = await _db.Users.SingleAsync(u => u.Id == stored.UserId, cancellationToken);
        stored.Consume(now);
        user.MarkEmailVerified(now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.email.verified", AuditOutcome.Success, now, "user", user.Id.ToString(), actorIdOverride: user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        string? email = EmailAddress.Normalize(request.Email);
        User? user = email is null ? null : await _db.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is null || string.IsNullOrEmpty(request.Password))
        {
            Hasher.VerifyHashedPassword(null!, DummyHash, request.Password ?? string.Empty);
            await AuditAnonymousAsync("identity.login.failed", now, cancellationToken);
            return Result.Failure<LoginResponse>(IdentityErrors.InvalidCredentials);
        }

        if (user.IsLockedAt(now))
        {
            await AuditAsync(user.Id, "identity.login.locked", AuditOutcome.Denied, now, cancellationToken);
            return Result.Failure<LoginResponse>(IdentityErrors.AccountLocked);
        }

        PasswordVerificationResult verification = Hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.RecordFailedAttempt(now, _options.MaxFailedAttempts, _options.LockoutDuration);
            await AuditAsync(user.Id, "identity.login.failed", AuditOutcome.Failure, now, cancellationToken);
            return Result.Failure<LoginResponse>(user.IsLockedAt(now) ? IdentityErrors.AccountLocked : IdentityErrors.InvalidCredentials);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.ChangePassword(Hasher.HashPassword(user, request.Password), now);
        }

        if (!user.IsEmailVerified)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<LoginResponse>(IdentityErrors.EmailNotVerified);
        }

        string token = SecretTokens.Generate(SecretTokens.SessionPrefix);
        var session = Session.Start(user.Id, SecretTokens.Hash(token), mfaVerified: false, now, _options.PendingMfaLifetime, _request.IpAddress, _request.UserAgent);
        _db.Sessions.Add(session);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.login.password_verified", AuditOutcome.Success, now, "user", user.Id.ToString(), actorIdOverride: user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new LoginResponse(
            token,
            session.ExpiresAt,
            user.IsMfaEnabled ? LoginNextSteps.MfaChallenge : LoginNextSteps.MfaEnrollment));
    }

    public async Task<Result<TotpEnrollmentResponse>> BeginTotpEnrollmentAsync(Guid userId, CancellationToken cancellationToken)
    {
        User user = await _db.Users.SingleAsync(u => u.Id == userId, cancellationToken);
        if (user.IsMfaEnabled)
        {
            return Result.Failure<TotpEnrollmentResponse>(IdentityErrors.MfaAlreadyEnabled);
        }

        byte[] secret = Totp.GenerateSecret();
        user.StartTotpEnrollment(_totpProtector.Protect(Totp.ToBase32(secret)), _timeProvider.GetUtcNow());
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(new TotpEnrollmentResponse(Totp.ToBase32(secret), Totp.BuildUri(_options.TotpIssuer, user.Email, secret)));
    }

    public async Task<Result<SessionResponse>> ConfirmTotpEnrollmentAsync(Guid userId, Guid sessionId, string code, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        User user = await _db.Users.SingleAsync(u => u.Id == userId, cancellationToken);
        if (user.IsMfaEnabled)
        {
            return Result.Failure<SessionResponse>(IdentityErrors.MfaAlreadyEnabled);
        }

        if (user.TotpSecretProtected is null)
        {
            return Result.Failure<SessionResponse>(IdentityErrors.MfaNotEnrolled);
        }

        long? step = Totp.Verify(UnprotectSecret(user), code, now, user.LastTotpStep);
        if (step is null)
        {
            return await RejectMfaAttemptAsync(user, sessionId, now, cancellationToken);
        }

        user.EnableMfa(step.Value, now);
        user.ClearFailedAttempts(now);

        var recoveryCodes = new List<string>(_options.RecoveryCodeCount);
        for (int i = 0; i < _options.RecoveryCodeCount; i++)
        {
            string recoveryCode = SecretTokens.GenerateRecoveryCode();
            recoveryCodes.Add(recoveryCode);
            _db.RecoveryCodes.Add(RecoveryCode.Create(user.Id, SecretTokens.Hash(recoveryCode), now));
        }

        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.mfa.enrolled", AuditOutcome.Success, now, "user", user.Id.ToString()));
        SessionResponse session = await PromoteSessionAsync(user, sessionId, now, cancellationToken);
        return Result.Success(session with { RecoveryCodes = recoveryCodes });
    }

    /// <summary>Second factor for a pending session: a TOTP code or a one-time recovery code.</summary>
    public async Task<Result<SessionResponse>> VerifyMfaAsync(Guid userId, Guid sessionId, string code, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        User user = await _db.Users.SingleAsync(u => u.Id == userId, cancellationToken);
        if (!user.IsMfaEnabled)
        {
            return Result.Failure<SessionResponse>(IdentityErrors.MfaNotEnrolled);
        }

        if (user.IsLockedAt(now))
        {
            return Result.Failure<SessionResponse>(IdentityErrors.AccountLocked);
        }

        long? step = Totp.Verify(UnprotectSecret(user), code, now, user.LastTotpStep);
        if (step is not null)
        {
            user.AcceptTotpStep(step.Value, now);
            _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.mfa.verified", AuditOutcome.Success, now, "user", user.Id.ToString()));
        }
        else
        {
            string hash = SecretTokens.Hash(SecretTokens.NormalizeRecoveryCode(code ?? string.Empty));
            RecoveryCode? recovery = await _db.RecoveryCodes.SingleOrDefaultAsync(
                c => c.UserId == user.Id && c.CodeHash == hash && c.UsedAt == null, cancellationToken);
            if (recovery is null)
            {
                return await RejectMfaAttemptAsync(user, sessionId, now, cancellationToken);
            }

            recovery.MarkUsed(now);
            _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.mfa.recovery_code_used", AuditOutcome.Success, now, "user", user.Id.ToString()));
        }

        user.ClearFailedAttempts(now);
        return Result.Success(await PromoteSessionAsync(user, sessionId, now, cancellationToken));
    }

    public async Task LogoutAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        Session? session = await _db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
        {
            return;
        }

        session.Revoke("logout", now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.session.logout", AuditOutcome.Success, now, "session", sessionId.ToString()));
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result> ChangePasswordAsync(Guid userId, Guid currentSessionId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        User user = await _db.Users.SingleAsync(u => u.Id == userId, cancellationToken);

        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            user.RecordFailedAttempt(now, _options.MaxFailedAttempts, _options.LockoutDuration);
            await AuditAsync(user.Id, "identity.password.change_failed", AuditOutcome.Failure, now, cancellationToken);
            return Result.Failure(IdentityErrors.InvalidCredentials);
        }

        Result passwordOk = PasswordPolicy.Validate(request.NewPassword, user.Email);
        if (passwordOk.IsFailure)
        {
            return passwordOk;
        }

        user.ChangePassword(Hasher.HashPassword(user, request.NewPassword), now);
        await RevokeSessionsAsync(user.Id, exceptSessionId: currentSessionId, "password_changed", now, cancellationToken);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.password.changed", AuditOutcome.Success, now, "user", user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);

        await SendAsync(user.Email, "Your Rasch password was changed",
            "Your password was just changed and other sessions were signed out. If this wasn't you, reset your password immediately and contact support.",
            "password_changed", cancellationToken);
        return Result.Success();
    }

    public async Task RequestPasswordResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? email = EmailAddress.Normalize(request.Email);
        User? user = email is null ? null : await _db.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is null)
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string token = SecretTokens.Generate();
        _db.UserTokens.Add(UserToken.Issue(user.Id, UserTokenPurpose.PasswordReset, SecretTokens.Hash(token), now, _options.PasswordResetLifetime));
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.password.reset_requested", AuditOutcome.Success, now, "user", user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);

        await SendAsync(user.Email, "Reset your Rasch password",
            $"Use this link to choose a new password:\n\n{_platform.DashboardBaseUrl}/reset-password?token={token}\n\nIt expires in {_options.PasswordResetLifetime.TotalMinutes:0} minutes. If you didn't ask for this, ignore this email.",
            "password_reset", cancellationToken);
    }

    public async Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        UserToken? stored = await FindUsableTokenAsync(request.Token, UserTokenPurpose.PasswordReset, now, cancellationToken);
        if (stored is null)
        {
            return Result.Failure(IdentityErrors.InvalidToken);
        }

        User user = await _db.Users.SingleAsync(u => u.Id == stored.UserId, cancellationToken);
        Result passwordOk = PasswordPolicy.Validate(request.NewPassword, user.Email);
        if (passwordOk.IsFailure)
        {
            return passwordOk;
        }

        stored.Consume(now);
        user.ChangePassword(Hasher.HashPassword(user, request.NewPassword), now);
        user.ClearFailedAttempts(now);
        await RevokeSessionsAsync(user.Id, exceptSessionId: null, "password_reset", now, cancellationToken);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.password.reset", AuditOutcome.Success, now, "user", user.Id.ToString(), actorIdOverride: user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Result<SessionResponse>> RejectMfaAttemptAsync(User user, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        user.RecordFailedAttempt(now, _options.MaxFailedAttempts, _options.LockoutDuration);
        if (user.IsLockedAt(now))
        {
            await RevokeSessionsAsync(user.Id, exceptSessionId: null, "mfa_lockout", now, cancellationToken);
        }

        await AuditAsync(user.Id, "identity.mfa.failed", AuditOutcome.Failure, now, cancellationToken);
        return Result.Failure<SessionResponse>(user.IsLockedAt(now) ? IdentityErrors.AccountLocked : IdentityErrors.InvalidMfaCode);
    }

    /// <summary>
    /// Replaces the pending session with a new fully-authenticated one. Issuing a new token (rather than flipping a flag)
    /// means a token captured before MFA can never become a full session.
    /// </summary>
    private async Task<SessionResponse> PromoteSessionAsync(User user, Guid pendingSessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Session pending = await _db.Sessions.SingleAsync(s => s.Id == pendingSessionId, cancellationToken);
        pending.Revoke("mfa_completed", now);

        string token = SecretTokens.Generate(SecretTokens.SessionPrefix);
        var session = Session.Start(user.Id, SecretTokens.Hash(token), mfaVerified: true, now, _options.SessionLifetime, _request.IpAddress, _request.UserAgent);
        _db.Sessions.Add(session);

        // Bootstrap applies only while no administrator exists, so a later demotion is never silently undone.
        if (user.PlatformRole is null
            && !string.IsNullOrWhiteSpace(_options.BootstrapPlatformAdminEmail)
            && string.Equals(EmailAddress.Normalize(_options.BootstrapPlatformAdminEmail), user.Email, StringComparison.Ordinal)
            && !await _db.Users.AnyAsync(u => u.PlatformRole == PlatformRoles.PlatformAdmin, cancellationToken))
        {
            user.SetPlatformRole(PlatformRoles.PlatformAdmin, now);
            _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.platform_role.bootstrapped", AuditOutcome.Success, now, "user", user.Id.ToString(),
                new Dictionary<string, string?> { ["role"] = PlatformRoles.PlatformAdmin }));
        }

        _db.AuditEntries.Add(AuditEntry.Create(_request, "identity.login.succeeded", AuditOutcome.Success, now, "user", user.Id.ToString()));
        await _db.SaveChangesAsync(cancellationToken);
        return new SessionResponse(token, session.ExpiresAt);
    }

    private async Task RevokeSessionsAsync(Guid userId, Guid? exceptSessionId, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<Session> sessions = await _db.Sessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != exceptSessionId)
            .ToListAsync(cancellationToken);
        foreach (Session session in sessions)
        {
            session.Revoke(reason, now);
        }
    }

    private Task<UserToken?> FindUsableTokenAsync(string? token, UserTokenPurpose purpose, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200)
        {
            return Task.FromResult<UserToken?>(null);
        }

        string hash = SecretTokens.Hash(token.Trim());
        return _db.UserTokens.SingleOrDefaultAsync(
            t => t.TokenHash == hash && t.Purpose == purpose && t.ConsumedAt == null && t.ExpiresAt > now,
            cancellationToken);
    }

    private byte[] UnprotectSecret(User user) => Totp.FromBase32(_totpProtector.Unprotect(user.TotpSecretProtected!));

    private async Task AuditAsync(Guid userId, string action, AuditOutcome outcome, DateTimeOffset now, CancellationToken cancellationToken)
    {
        _db.AuditEntries.Add(AuditEntry.Create(_request, action, outcome, now, "user", userId.ToString()));
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task AuditAnonymousAsync(string action, DateTimeOffset now, CancellationToken cancellationToken)
    {
        _db.AuditEntries.Add(AuditEntry.Create(_request, action, AuditOutcome.Failure, now));
        await _db.SaveChangesAsync(cancellationToken);
    }

    private Task SendAsync(string to, string subject, string body, string category, CancellationToken cancellationToken) =>
        _email.SendAsync(new EmailMessage(to, subject, body, category), cancellationToken);
}
