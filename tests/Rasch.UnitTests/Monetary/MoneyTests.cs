using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.UnitTests.Monetary;

public sealed class MoneyTests
{
    [Fact]
    public void FromMajorUnits_ConvertsToExactMinorUnits()
    {
        Money amount = Money.FromMajorUnits(1500.25m, Currency.NGN);

        amount.MinorUnits.ShouldBe(150_025);
        amount.Currency.ShouldBe(Currency.NGN);
    }

    [Fact]
    public void FromMajorUnits_UsesCurrencySpecificPrecision()
    {
        Money amount = Money.FromMajorUnits(1.000001m, Currency.USDC);

        amount.MinorUnits.ShouldBe(1_000_001);
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("10.555")]
    public void FromMajorUnits_RejectsMorePrecisionThanCurrencyAllows(string amount)
    {
        Should.Throw<ArgumentException>(() => Money.FromMajorUnits(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Currency.NGN));
    }

    [Fact]
    public void FromMajorUnits_RejectsAmountsBeyondRepresentableRange()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Money.FromMajorUnits(decimal.MaxValue / 10, Currency.NGN));
    }

    [Fact]
    public void Add_SameCurrency_SumsMinorUnits()
    {
        Money result = Money.FromMinorUnits(10_000, Currency.NGN) + Money.FromMinorUnits(250, Currency.NGN);

        result.ShouldBe(Money.FromMinorUnits(10_250, Currency.NGN));
    }

    [Fact]
    public void Subtract_CanProduceNegativeAmount()
    {
        Money result = Money.FromMinorUnits(100, Currency.NGN) - Money.FromMinorUnits(250, Currency.NGN);

        result.MinorUnits.ShouldBe(-150);
        result.IsNegative.ShouldBeTrue();
    }

    [Fact]
    public void Add_DifferentCurrencies_IsRejected()
    {
        Money naira = Money.FromMinorUnits(100, Currency.NGN);
        Money dollars = Money.FromMinorUnits(100, Currency.USD);

        CurrencyMismatchException ex = Should.Throw<CurrencyMismatchException>(() => naira + dollars);
        ex.Expected.ShouldBe(Currency.NGN);
        ex.Actual.ShouldBe(Currency.USD);
    }

    [Fact]
    public void Compare_DifferentCurrencies_IsRejected()
    {
        Money naira = Money.FromMinorUnits(100, Currency.NGN);
        Money cedis = Money.FromMinorUnits(100, Currency.GHS);

        Should.Throw<CurrencyMismatchException>(() => naira > cedis);
    }

    [Fact]
    public void Add_Overflow_IsRejectedInsteadOfWrapping()
    {
        Money max = Money.FromMinorUnits(long.MaxValue, Currency.NGN);

        Should.Throw<OverflowException>(() => max + Money.FromMinorUnits(1, Currency.NGN));
    }

    [Fact]
    public void Negate_MinValue_IsRejectedInsteadOfWrapping()
    {
        Should.Throw<OverflowException>(() => -Money.FromMinorUnits(long.MinValue, Currency.NGN));
    }

    [Fact]
    public void Equality_IsByAmountAndCurrency()
    {
        Money.FromMinorUnits(100, Currency.NGN).ShouldBe(Money.FromMinorUnits(100, Currency.NGN));
        Money.FromMinorUnits(100, Currency.NGN).ShouldNotBe(Money.FromMinorUnits(100, Currency.USD));
    }

    [Fact]
    public void ToString_FormatsWithCurrencyPrecisionAndInvariantCulture()
    {
        Money.FromMinorUnits(150_025, Currency.NGN).ToString().ShouldBe("NGN 1500.25");
        Money.FromMinorUnits(1, Currency.USDC).ToString().ShouldBe("USDC 0.000001");
    }

    [Fact]
    public void ToMajorUnits_RoundTripsExactly()
    {
        Money amount = Money.FromMajorUnits(123_456_789.01m, Currency.NGN);

        amount.ToMajorUnits().ShouldBe(123_456_789.01m);
    }
}
