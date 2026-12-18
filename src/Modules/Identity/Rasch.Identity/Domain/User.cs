using Rasch.Identity.Contracts;
using Rasch.SharedKernel.Domain;

namespace Rasch.Identity.Domain;

internal sealed class User : AggregateRoot<Guid>
{
    public const int MaxDisplayNameLength = 100;

    private User()
        : base(Guid.Empty)
    {
        Email = string.Empty;
        DisplayName = string.Empty;
        PasswordHash = string.Empty;
    }

    /// <summary>Normalised (trimmed, lower-case). Unique.</summary>
    public string Email { get; private set; }

    public string DisplayName { get; private set; }

    public string PasswordHash { get; private set; }

    public DateTimeOffset? EmailVerifiedAt { get; private set; }

    /// <summary>TOTP secret encrypted with ASP.NET Core Data Protection. Set at enrolment start; active once <see cref="MfaEnabledAt"/> is set.</summary>
    public string? TotpSecretProtected { get; private set; }

    public DateTimeOffset? MfaEnabledAt { get; private set; }

    /// <summary>Last accepted TOTP time step; codes at or before it are rejected as replays.</summary>
    public long LastTotpStep { get; private set; }

    public int FailedAttempts { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public string? PlatformRole { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsEmailVerified => EmailVerifiedAt is not null;

    public bool IsMfaEnabled => MfaEnabledAt is not null;

    public static User Register(Guid id, string normalizedEmail, string displayName, string passwordHash, DateTimeOffset now)
    {
        var user = new User
        {
            Id = id,
            Email = normalizedEmail,
            DisplayName = displayName,
            PasswordHash = passwordHash,
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.Raise(new UserRegistered(id, now));
        return user;
    }

    public bool IsLockedAt(DateTimeOffset now) => LockedUntil is { } until && until > now;

    public void RecordFailedAttempt(DateTimeOffset now, int maxAttempts, TimeSpan lockoutDuration)
    {
        FailedAttempts++;
        if (FailedAttempts >= maxAttempts)
        {
            LockedUntil = now.Add(lockoutDuration);
            FailedAttempts = 0;
        }

        UpdatedAt = now;
    }

    public void ClearFailedAttempts(DateTimeOffset now)
    {
        if (FailedAttempts == 0 && LockedUntil is null)
        {
            return;
        }

        FailedAttempts = 0;
        LockedUntil = null;
        UpdatedAt = now;
    }

    public void MarkEmailVerified(DateTimeOffset now)
    {
        if (EmailVerifiedAt is not null)
        {
            return;
        }

        EmailVerifiedAt = now;
        UpdatedAt = now;
        Raise(new UserEmailVerified(Id, now));
    }

    public void StartTotpEnrollment(string protectedSecret, DateTimeOffset now)
    {
        if (IsMfaEnabled)
        {
            throw new InvalidOperationException("MFA is already enabled.");
        }

        TotpSecretProtected = protectedSecret;
        UpdatedAt = now;
    }

    public void EnableMfa(long acceptedStep, DateTimeOffset now)
    {
        MfaEnabledAt = now;
        LastTotpStep = acceptedStep;
        UpdatedAt = now;
    }

    public void AcceptTotpStep(long step, DateTimeOffset now)
    {
        LastTotpStep = step;
        UpdatedAt = now;
    }

    public void ChangePassword(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = passwordHash;
        UpdatedAt = now;
    }

    public void SetPlatformRole(string? role, DateTimeOffset now)
    {
        if (role is not null && !PlatformRoles.IsDefined(role))
        {
            throw new ArgumentException($"Unknown platform role '{role}'.", nameof(role));
        }

        PlatformRole = role;
        UpdatedAt = now;
    }
}
