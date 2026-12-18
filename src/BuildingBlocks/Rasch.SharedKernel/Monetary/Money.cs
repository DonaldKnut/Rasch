using System.Globalization;

namespace Rasch.SharedKernel.Monetary;

/// <summary>
/// An exact monetary amount stored as an integer count of minor units (e.g. kobo) in a single currency.
/// Arithmetic is checked for overflow and refuses to combine different currencies.
/// </summary>
public sealed record Money : IComparable<Money>
{
    private Money(long minorUnits, Currency currency)
    {
        MinorUnits = minorUnits;
        Currency = currency;
    }

    public long MinorUnits { get; }

    public Currency Currency { get; }

    public bool IsZero => MinorUnits == 0;

    public bool IsPositive => MinorUnits > 0;

    public bool IsNegative => MinorUnits < 0;

    public static Money FromMinorUnits(long minorUnits, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return new Money(minorUnits, currency);
    }

    public static Money Zero(Currency currency) => FromMinorUnits(0, currency);

    /// <summary>
    /// Converts a major-unit amount (e.g. 1500.25 NGN) to minor units.
    /// Rejects amounts with more decimal places than the currency supports instead of rounding silently.
    /// </summary>
    public static Money FromMajorUnits(decimal amount, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        decimal scaled;
        long minorUnits;
        try
        {
            scaled = amount * currency.MinorUnitsPerMajorUnit;
            minorUnits = decimal.ToInt64(decimal.Truncate(scaled));
        }
        catch (OverflowException ex)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, $"Amount exceeds the representable range: {ex.Message}");
        }

        if (scaled != minorUnits)
        {
            throw new ArgumentException(
                $"Amount {amount.ToString(CultureInfo.InvariantCulture)} has more than {currency.MinorUnits} decimal places allowed for {currency.Code}.",
                nameof(amount));
        }

        return new Money(minorUnits, currency);
    }

    public decimal ToMajorUnits() => (decimal)MinorUnits / Currency.MinorUnitsPerMajorUnit;

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(checked(MinorUnits + other.MinorUnits), Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(checked(MinorUnits - other.MinorUnits), Currency);
    }

    public Money Negate() => new(checked(-MinorUnits), Currency);

    /// <summary>
    /// Multiplies by a rate (e.g. a 1.5% fee is 0.015m) and rounds to whole minor units with an explicit rounding mode.
    /// </summary>
    public Money MultiplyByRate(decimal rate, MidpointRounding rounding)
    {
        try
        {
            decimal scaled = decimal.Round(MinorUnits * rate, 0, rounding);
            return new Money(decimal.ToInt64(scaled), Currency);
        }
        catch (OverflowException ex)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), rate, $"Result exceeds the representable range: {ex.Message}");
        }
    }

    /// <summary>
    /// Splits this amount in proportion to <paramref name="ratios"/> without losing or creating a single minor unit.
    /// Uses the largest-remainder method; ties go to the earlier share.
    /// </summary>
    public IReadOnlyList<Money> Allocate(IReadOnlyList<long> ratios)
    {
        ArgumentNullException.ThrowIfNull(ratios);
        if (ratios.Count == 0)
        {
            throw new ArgumentException("At least one ratio is required.", nameof(ratios));
        }

        if (ratios.Any(r => r < 0))
        {
            throw new ArgumentException("Ratios cannot be negative.", nameof(ratios));
        }

        Int128 total = 0;
        foreach (long ratio in ratios)
        {
            total += ratio;
        }

        if (total == 0)
        {
            throw new ArgumentException("At least one ratio must be positive.", nameof(ratios));
        }

        long[] shares = new long[ratios.Count];
        Int128[] remainders = new Int128[ratios.Count];
        long allocated = 0;
        for (int i = 0; i < ratios.Count; i++)
        {
            Int128 product = (Int128)MinorUnits * ratios[i];
            shares[i] = (long)(product / total);
            remainders[i] = Int128.Abs(product % total);
            allocated = checked(allocated + shares[i]);
        }

        long leftover = checked(MinorUnits - allocated);
        int step = Math.Sign(leftover);
        foreach (int index in Enumerable.Range(0, ratios.Count)
            .Where(i => ratios[i] > 0)
            .OrderByDescending(i => remainders[i])
            .ThenBy(i => i)
            .Take((int)Math.Abs(leftover)))
        {
            shares[index] += step;
        }

        return shares.Select(share => new Money(share, Currency)).ToList();
    }

    public int CompareTo(Money? other)
    {
        ArgumentNullException.ThrowIfNull(other);
        EnsureSameCurrency(other);
        return MinorUnits.CompareTo(other.MinorUnits);
    }

    public static Money operator +(Money left, Money right) => left.Add(right);

    public static Money operator -(Money left, Money right) => left.Subtract(right);

    public static Money operator -(Money value) => value.Negate();

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Currency.Code} {ToMajorUnits().ToString("F" + Currency.MinorUnits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)}");

    private void EnsureSameCurrency(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!Currency.Equals(other.Currency))
        {
            throw new CurrencyMismatchException(Currency, other.Currency);
        }
    }
}
