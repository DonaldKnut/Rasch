using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Rasch.Identity.Security;

/// <summary>
/// High-entropy bearer secrets (sessions, API keys, email links, recovery codes). Only SHA-256 hashes are stored:
/// 256-bit random secrets need no slow hash, and a database leak does not reveal usable credentials.
/// </summary>
internal static class SecretTokens
{
    public const string SessionPrefix = "rss_";
    public const string TestKeyPrefix = "rk_test_";
    public const string LiveKeyPrefix = "rk_live_";

    private const string RecoveryAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    public static string Generate(string prefix = "") =>
        prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Human-typeable one-time code, e.g. <c>k7m2p-q9xw4</c> (~50 bits).</summary>
    public static string GenerateRecoveryCode()
    {
        Span<char> chars = stackalloc char[11];
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = i == 5 ? '-' : RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
        }

        return new string(chars);
    }

    public static string NormalizeRecoveryCode(string code) =>
        code.Trim().ToLowerInvariant().Replace(" ", string.Empty, StringComparison.Ordinal);
}
