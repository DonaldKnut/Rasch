namespace Rasch.Identity.Application;

public sealed record RegisterRequest(string Email, string Password, string DisplayName);

public sealed record TokenRequest(string Token);

public sealed record LoginRequest(string Email, string Password);

public sealed record MfaCodeRequest(string Code);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

public static class LoginNextSteps
{
    public const string MfaEnrollment = "mfa_enrollment";
    public const string MfaChallenge = "mfa_challenge";
}

/// <summary>A password-verified session that may only be used to complete MFA.</summary>
public sealed record LoginResponse(string SessionToken, DateTimeOffset ExpiresAt, string NextStep);

public sealed record TotpEnrollmentResponse(string Secret, string OtpAuthUri);

/// <summary>A fully authenticated session. <see cref="RecoveryCodes"/> is only present right after enrolment.</summary>
public sealed record SessionResponse(string SessionToken, DateTimeOffset ExpiresAt, IReadOnlyList<string>? RecoveryCodes = null);

public sealed record MeResponse(
    string Kind,
    Guid? UserId,
    string? Email,
    string? DisplayName,
    bool? EmailVerified,
    bool? MfaEnabled,
    string? PlatformRole,
    Guid? BusinessId,
    IReadOnlyList<string>? Scopes,
    string Environment);

public sealed record CreateApiKeyRequest(string Name, IReadOnlyList<string> Scopes);

public sealed record CreatedApiKeyResponse(Guid Id, string Name, string Secret, string DisplayPrefix, string Environment, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt);

public sealed record ApiKeyDto(Guid Id, string Name, string DisplayPrefix, string Environment, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt);

public sealed record SetPlatformRoleRequest(string? Role);
