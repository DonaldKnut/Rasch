using System.Collections.Frozen;

namespace Rasch.SharedKernel.Monetary;

/// <summary>
/// A currency or digital asset the platform recognises, with its exact minor-unit precision.
/// Instances are only obtainable from the registry, so two currencies with the same code are always equal.
/// </summary>
public sealed record Currency
{
    public static readonly Currency NGN = new("NGN", 2, CurrencyKind.Fiat);
    public static readonly Currency USD = new("USD", 2, CurrencyKind.Fiat);
    public static readonly Currency GBP = new("GBP", 2, CurrencyKind.Fiat);
    public static readonly Currency EUR = new("EUR", 2, CurrencyKind.Fiat);
    public static readonly Currency GHS = new("GHS", 2, CurrencyKind.Fiat);
    public static readonly Currency KES = new("KES", 2, CurrencyKind.Fiat);
    public static readonly Currency USDC = new("USDC", 6, CurrencyKind.DigitalAsset);
    public static readonly Currency USDT = new("USDT", 6, CurrencyKind.DigitalAsset);

    private static readonly FrozenDictionary<string, Currency> Registry =
        new[] { NGN, USD, GBP, EUR, GHS, KES, USDC, USDT }
            .ToFrozenDictionary(c => c.Code, StringComparer.Ordinal);

    private Currency(string code, int minorUnits, CurrencyKind kind)
    {
        Code = code;
        MinorUnits = minorUnits;
        Kind = kind;
        MinorUnitsPerMajorUnit = PowerOfTen(minorUnits);
    }

    public string Code { get; }

    /// <summary>Number of decimal places in one major unit (2 for NGN kobo, 6 for USDC).</summary>
    public int MinorUnits { get; }

    public CurrencyKind Kind { get; }

    public long MinorUnitsPerMajorUnit { get; }

    public static IReadOnlyCollection<Currency> All => Registry.Values;

    public static Currency FromCode(string code) =>
        TryFromCode(code, out Currency? currency)
            ? currency
            : throw new UnsupportedCurrencyException(code);

    public static bool TryFromCode(string? code, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Currency? currency)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            currency = null;
            return false;
        }

        return Registry.TryGetValue(code.Trim().ToUpperInvariant(), out currency);
    }

    public override string ToString() => Code;

    private static long PowerOfTen(int exponent)
    {
        long result = 1;
        for (int i = 0; i < exponent; i++)
        {
            result = checked(result * 10);
        }

        return result;
    }
}

public enum CurrencyKind
{
    Fiat = 1,
    DigitalAsset = 2,
}
