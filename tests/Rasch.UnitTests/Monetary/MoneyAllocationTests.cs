using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.UnitTests.Monetary;

public sealed class MoneyAllocationTests
{
    private static readonly Currency Ngn = Currency.FromCode("NGN");

    [Fact]
    public void Allocate_NeverLosesOrCreatesMinorUnits()
    {
        Money total = Money.FromMinorUnits(100, Ngn);

        IReadOnlyList<Money> shares = total.Allocate([1, 1, 1]);

        shares.Select(s => s.MinorUnits).ShouldBe([34, 33, 33]);
        shares.Sum(s => s.MinorUnits).ShouldBe(100);
    }

    [Fact]
    public void Allocate_GivesRemainderToLargestFractions()
    {
        // 7 split 1:2 is 2.33 / 4.67; the spare unit goes to the larger fraction.
        Money.FromMinorUnits(7, Ngn).Allocate([1, 2]).Select(s => s.MinorUnits).ShouldBe([2, 5]);
    }

    [Fact]
    public void Allocate_HandlesNegativeAmounts()
    {
        IReadOnlyList<Money> shares = Money.FromMinorUnits(-100, Ngn).Allocate([1, 1, 1]);
        shares.Sum(s => s.MinorUnits).ShouldBe(-100);
        shares.Select(s => s.MinorUnits).ShouldBe([-34, -33, -33]);
    }

    [Fact]
    public void Allocate_ZeroRatioGetsNothing()
    {
        Money.FromMinorUnits(10, Ngn).Allocate([0, 3]).Select(s => s.MinorUnits).ShouldBe([0, 10]);
    }

    [Fact]
    public void Allocate_DoesNotOverflowForLargeAmountsAndRatios()
    {
        IReadOnlyList<Money> shares = Money.FromMinorUnits(long.MaxValue, Ngn).Allocate([long.MaxValue, long.MaxValue]);
        shares.Aggregate(0L, (sum, s) => checked(sum + s.MinorUnits)).ShouldBe(long.MaxValue);
    }

    [Theory]
    [InlineData(new long[0])]
    [InlineData(new long[] { 0, 0 })]
    [InlineData(new long[] { 1, -1 })]
    public void Allocate_RejectsInvalidRatios(long[] ratios)
    {
        Should.Throw<ArgumentException>(() => Money.FromMinorUnits(10, Ngn).Allocate(ratios));
    }

    [Theory]
    [InlineData(10_000, "0.015", MidpointRounding.ToEven, 150)]
    [InlineData(10_050, "0.015", MidpointRounding.ToEven, 151)]
    [InlineData(10_100, "0.015", MidpointRounding.AwayFromZero, 152)]
    [InlineData(10_100, "0.015", MidpointRounding.ToZero, 151)]
    [InlineData(33, "0.5", MidpointRounding.ToEven, 16)]
    [InlineData(33, "0.5", MidpointRounding.AwayFromZero, 17)]
    public void MultiplyByRate_RoundsWithExplicitMode(long minorUnits, string rate, MidpointRounding rounding, long expected)
    {
        Money.FromMinorUnits(minorUnits, Ngn)
            .MultiplyByRate(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture), rounding)
            .ShouldBe(Money.FromMinorUnits(expected, Ngn));
    }

    [Fact]
    public void MultiplyByRate_RejectsOverflow()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Money.FromMinorUnits(long.MaxValue, Ngn).MultiplyByRate(2m, MidpointRounding.ToEven));
    }
}
