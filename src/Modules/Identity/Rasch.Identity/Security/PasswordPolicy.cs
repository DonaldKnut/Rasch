using System.Collections.Frozen;
using Rasch.Identity.Contracts;
using Rasch.SharedKernel.Results;

namespace Rasch.Identity.Security;

/// <summary>
/// NIST SP 800-63B style: long passphrases, no composition rules, reject common and context-derived passwords.
/// </summary>
internal static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    private static readonly FrozenSet<string> Common = new[]
    {
        "password1234", "password12345", "passw0rd1234", "123456789012", "qwertyuiop12", "qwerty123456",
        "iloveyou1234", "admin1234567", "welcome12345", "letmein12345", "abcdefghijkl", "111111111111",
        "000000000000", "123123123123", "monkey123456", "dragon123456", "football1234", "baseball1234",
        "changeme1234", "rasch1234567", "nigeria12345", "lagos1234567",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static Result Validate(string? password, string email)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            return Result.Failure(IdentityErrors.WeakPassword($"Use at least {MinLength} characters."));
        }

        if (password.Length > MaxLength)
        {
            return Result.Failure(IdentityErrors.WeakPassword($"Use at most {MaxLength} characters."));
        }

        if (Common.Contains(password) || password.Distinct().Count() <= 2)
        {
            return Result.Failure(IdentityErrors.WeakPassword("This password is too common."));
        }

        string localPart = email.Split('@')[0];
        if (localPart.Length >= 4 && password.Contains(localPart, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(IdentityErrors.WeakPassword("The password must not contain your email address."));
        }

        return Result.Success();
    }
}
