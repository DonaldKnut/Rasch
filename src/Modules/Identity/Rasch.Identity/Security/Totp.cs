using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Rasch.Identity.Security;

/// <summary>
/// Time-based one-time passwords (RFC 6238 over RFC 4226), compatible with standard authenticator apps.
/// </summary>
internal static class Totp
{
    public const int Digits = 6;
    public const int StepSeconds = 30;
    public const int SecretLength = 20;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static byte[] GenerateSecret() => RandomNumberGenerator.GetBytes(SecretLength);

    public static long TimeStepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    public static string Compute(byte[] secret, long timeStep, int digits = Digits)
    {
        ArgumentNullException.ThrowIfNull(secret);

        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, timeStep);

        // SHA-1 is mandated by RFC 6238 for authenticator-app interoperability; HMAC-SHA-1 remains secure for this use.
#pragma warning disable CA5350
        byte[] hash = HMACSHA1.HashData(secret, counter);
#pragma warning restore CA5350

        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];

        int modulus = 1;
        for (int i = 0; i < digits; i++)
        {
            modulus *= 10;
        }

        return (binary % modulus).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    /// <summary>
    /// Accepts the current step and one step either side (clock drift). Returns the matched step, which must be
    /// greater than <paramref name="lastUsedStep"/> so a code cannot be replayed.
    /// </summary>
    public static long? Verify(byte[] secret, string? code, DateTimeOffset now, long lastUsedStep)
    {
        if (code is null)
        {
            return null;
        }

        string candidate = code.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (candidate.Length != Digits || !candidate.All(char.IsAsciiDigit))
        {
            return null;
        }

        long current = TimeStepAt(now);
        long? matched = null;
        for (long step = current - 1; step <= current + 1; step++)
        {
            bool equal = CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Compute(secret, step)),
                Encoding.ASCII.GetBytes(candidate));
            if (equal && step > lastUsedStep)
            {
                matched = step;
            }
        }

        return matched;
    }

    public static string BuildUri(string issuer, string accountName, byte[] secret) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(accountName)}?secret={ToBase32(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}");

    public static string ToBase32(ReadOnlySpan<byte> data)
    {
        var builder = new StringBuilder((data.Length + 4) / 5 * 8);
        int buffer = 0;
        int bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                builder.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            builder.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return builder.ToString();
    }

    public static byte[] FromBase32(string encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        string input = encoded.TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>(input.Length * 5 / 8);
        int buffer = 0;
        int bits = 0;
        foreach (char c in input)
        {
            int value = Base32Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (value < 0)
            {
                throw new FormatException($"'{c}' is not a base32 character.");
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return [.. output];
    }
}
