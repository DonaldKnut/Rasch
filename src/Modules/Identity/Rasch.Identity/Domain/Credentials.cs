using Rasch.Identity.Contracts;
using Rasch.SharedKernel.Domain;

namespace Rasch.Identity.Domain;

/// <summary>A revocable login session. The bearer token is stored only as a SHA-256 hash.</summary>
internal sealed class Session : Entity<Guid>
{
    private Session()
        : base(Guid.Empty)
    {
        TokenHash = string.Empty;
    }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; }

    /// <summary>False until the user completes the second factor; such sessions can only reach MFA endpoints.</summary>
    public bool MfaVerified { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevocationReason { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public static Session Start(Guid userId, string tokenHash, bool mfaVerified, DateTimeOffset now, TimeSpan lifetime, string? ipAddress, string? userAgent) => new()
    {
        Id = Guid.CreateVersion7(now),
        UserId = userId,
        TokenHash = tokenHash,
        MfaVerified = mfaVerified,
        CreatedAt = now,
        ExpiresAt = now.Add(lifetime),
        LastSeenAt = now,
        IpAddress = ipAddress,
        UserAgent = userAgent is { Length: > 300 } ua ? ua[..300] : userAgent,
    };

    public bool IsActiveAt(DateTimeOffset now, TimeSpan idleTimeout) =>
        RevokedAt is null && now < ExpiresAt && now < LastSeenAt.Add(idleTimeout);

    public bool Touch(DateTimeOffset now, TimeSpan minimumInterval)
    {
        if (now - LastSeenAt < minimumInterval)
        {
            return false;
        }

        LastSeenAt = now;
        return true;
    }

    public void Revoke(string reason, DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        RevocationReason = reason;
    }
}

internal enum UserTokenPurpose
{
    EmailVerification = 1,
    PasswordReset = 2,
}

/// <summary>Single-use emailed token (verification or password reset), stored hashed.</summary>
internal sealed class UserToken : Entity<Guid>
{
    private UserToken()
        : base(Guid.Empty)
    {
        TokenHash = string.Empty;
    }

    public Guid UserId { get; private set; }

    public UserTokenPurpose Purpose { get; private set; }

    public string TokenHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public static UserToken Issue(Guid userId, UserTokenPurpose purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime) => new()
    {
        Id = Guid.CreateVersion7(now),
        UserId = userId,
        Purpose = purpose,
        TokenHash = tokenHash,
        CreatedAt = now,
        ExpiresAt = now.Add(lifetime),
    };

    public bool IsUsableAt(DateTimeOffset now) => ConsumedAt is null && now < ExpiresAt;

    public void Consume(DateTimeOffset now) => ConsumedAt = now;
}

internal sealed class RecoveryCode : Entity<Guid>
{
    private RecoveryCode()
        : base(Guid.Empty)
    {
        CodeHash = string.Empty;
    }

    public Guid UserId { get; private set; }

    public string CodeHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public static RecoveryCode Create(Guid userId, string codeHash, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        UserId = userId,
        CodeHash = codeHash,
        CreatedAt = now,
    };

    public void MarkUsed(DateTimeOffset now) => UsedAt = now;
}

/// <summary>
/// A business's server-to-server credential. Bound to one environment (sandbox <c>rk_test_</c> or production
/// <c>rk_live_</c>) and to an explicit set of scopes. The secret is shown once and stored only as a hash.
/// </summary>
internal sealed class ApiKey : AggregateRoot<Guid>
{
    public const int MaxNameLength = 100;
    public const int DisplayPrefixLength = 12;

    private ApiKey()
        : base(Guid.Empty)
    {
        Name = string.Empty;
        DisplayPrefix = string.Empty;
        TokenHash = string.Empty;
        Environment = string.Empty;
        Scopes = [];
    }

    public Guid BusinessId { get; private set; }

    public string Name { get; private set; }

    /// <summary>First characters of the secret (e.g. <c>rk_test_AbCd</c>) so users can tell keys apart.</summary>
    public string DisplayPrefix { get; private set; }

    public string TokenHash { get; private set; }

    public string Environment { get; private set; }

    public string[] Scopes { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastUsedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? RevokedByUserId { get; private set; }

    public bool IsActive => RevokedAt is null;

    public static ApiKey Create(Guid businessId, string name, string secret, string environment, IEnumerable<string> scopes, Guid createdBy, DateTimeOffset now, string tokenHash)
    {
        var key = new ApiKey
        {
            Id = Guid.CreateVersion7(now),
            BusinessId = businessId,
            Name = name,
            DisplayPrefix = secret[..DisplayPrefixLength],
            TokenHash = tokenHash,
            Environment = environment,
            Scopes = scopes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            CreatedByUserId = createdBy,
            CreatedAt = now,
        };
        key.Raise(new ApiKeyCreated(key.Id, businessId, environment, now));
        return key;
    }

    public bool Touch(DateTimeOffset now, TimeSpan minimumInterval)
    {
        if (LastUsedAt is { } last && now - last < minimumInterval)
        {
            return false;
        }

        LastUsedAt = now;
        return true;
    }

    public void Revoke(Guid byUserId, DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        RevokedByUserId = byUserId;
        Raise(new ApiKeyRevoked(Id, BusinessId, now));
    }
}
