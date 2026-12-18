using System.Net.Mail;

namespace Rasch.Identity.Contracts;

/// <summary>Canonical form of an email address used for identity matching across modules.</summary>
public static class EmailAddress
{
    public const int MaxLength = 254;

    /// <summary>Trimmed, lower-cased address, or <c>null</c> if it is not a plausible single address.</summary>
    public static string? Normalize(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        string trimmed = email.Trim().ToLowerInvariant();
        return trimmed.Length <= MaxLength
            && MailAddress.TryCreate(trimmed, out MailAddress? parsed)
            && string.Equals(parsed.Address, trimmed, StringComparison.Ordinal)
            && parsed.Host.Contains('.', StringComparison.Ordinal)
                ? trimmed
                : null;
    }
}
