using System.ComponentModel.DataAnnotations;

namespace Rasch.Identity.Application;

public sealed class RaschIdentityOptions
{
    public const string SectionName = "Identity";

    [Range(3, 20)]
    public int MaxFailedAttempts { get; set; } = 5;

    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromHours(12);

    public TimeSpan SessionIdleTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Lifetime of a session that has passed the password step but not yet the second factor.</summary>
    public TimeSpan PendingMfaLifetime { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan EmailVerificationLifetime { get; set; } = TimeSpan.FromHours(24);

    public TimeSpan PasswordResetLifetime { get; set; } = TimeSpan.FromMinutes(30);

    [Range(1, 100)]
    public int MaxActiveApiKeysPerBusiness { get; set; } = 10;

    [Range(5, 20)]
    public int RecoveryCodeCount { get; set; } = 10;

    [Required]
    public string TotpIssuer { get; set; } = "Rasch";

    /// <summary>
    /// Bootstrap only: a verified user with this email is granted <c>platform_admin</c> on sign-in while no platform
    /// administrator exists. Leave empty once the first administrator exists.
    /// </summary>
    public string? BootstrapPlatformAdminEmail { get; set; }
}
