using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Results;

namespace Rasch.Identity.Contracts;

public sealed record UserSummaryDto(Guid Id, string Email, string DisplayName, bool EmailVerified);

/// <summary>Read-only user lookups for other modules.</summary>
public interface IUserDirectory
{
    Task<UserSummaryDto?> GetByIdAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserSummaryDto?> GetByEmailAsync(string email, CancellationToken cancellationToken);
}

public sealed record UserRegistered(Guid UserId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record UserEmailVerified(Guid UserId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record ApiKeyCreated(Guid ApiKeyId, Guid BusinessId, string Environment, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record ApiKeyRevoked(Guid ApiKeyId, Guid BusinessId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public static class IdentityErrorCodes
{
    public const string InvalidRequest = "identity.invalid_request";
    public const string WeakPassword = "identity.weak_password";
    public const string InvalidCredentials = "identity.invalid_credentials";
    public const string AccountLocked = "identity.account_locked";
    public const string InvalidToken = "identity.invalid_token";
    public const string InvalidMfaCode = "identity.invalid_mfa_code";
    public const string MfaAlreadyEnabled = "identity.mfa_already_enabled";
    public const string MfaNotEnrolled = "identity.mfa_not_enrolled";
    public const string EmailNotVerified = "identity.email_not_verified";
    public const string UserNotFound = "identity.user_not_found";
    public const string ApiKeyNotFound = "identity.api_key_not_found";
    public const string ApiKeyLimitReached = "identity.api_key_limit_reached";
    public const string ScopeNotAllowed = "identity.scope_not_allowed";
    public const string BusinessNotActive = "identity.business_not_active";
    public const string InvalidRole = "identity.invalid_role";
}

public static class IdentityErrors
{
    public static Error InvalidRequest(string message) => Error.Validation(IdentityErrorCodes.InvalidRequest, message);

    public static Error WeakPassword(string message) => Error.Validation(IdentityErrorCodes.WeakPassword, message);

    public static readonly Error InvalidCredentials =
        Error.Unauthorized(IdentityErrorCodes.InvalidCredentials, "The email or password is incorrect.");

    public static readonly Error AccountLocked =
        Error.Forbidden(IdentityErrorCodes.AccountLocked, "Too many failed attempts. Try again later or reset your password.");

    public static readonly Error InvalidToken =
        Error.Validation(IdentityErrorCodes.InvalidToken, "The link is invalid or has expired.");

    public static readonly Error InvalidMfaCode =
        Error.Unauthorized(IdentityErrorCodes.InvalidMfaCode, "The verification code is incorrect.");

    public static readonly Error MfaAlreadyEnabled =
        Error.Conflict(IdentityErrorCodes.MfaAlreadyEnabled, "Two-factor authentication is already enabled.");

    public static readonly Error MfaNotEnrolled =
        Error.Conflict(IdentityErrorCodes.MfaNotEnrolled, "Two-factor authentication has not been set up.");

    public static readonly Error EmailNotVerified =
        Error.Forbidden(IdentityErrorCodes.EmailNotVerified, "Verify your email address first.");

    public static Error UserNotFound(Guid userId) => Error.NotFound(IdentityErrorCodes.UserNotFound, $"User {userId} does not exist.");

    public static Error ApiKeyNotFound(Guid keyId) => Error.NotFound(IdentityErrorCodes.ApiKeyNotFound, $"API key {keyId} does not exist.");

    public static Error ApiKeyLimitReached(int limit) =>
        Error.Conflict(IdentityErrorCodes.ApiKeyLimitReached, $"A business may have at most {limit} active API keys.");

    public static Error ScopeNotAllowed(string scope) =>
        Error.Forbidden(IdentityErrorCodes.ScopeNotAllowed, $"Scope '{scope}' cannot be granted to this API key.");

    public static readonly Error BusinessNotActive =
        Error.Forbidden(IdentityErrorCodes.BusinessNotActive, "Live API keys require a business that has passed verification.");

    public static Error InvalidRole(string role) => Error.Validation(IdentityErrorCodes.InvalidRole, $"Role '{role}' is not defined.");
}
