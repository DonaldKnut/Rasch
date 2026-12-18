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
