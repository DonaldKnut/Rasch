using Rasch.SharedKernel.Monetary;
using Rasch.Transactions.Domain;
using Shouldly;

namespace Rasch.UnitTests.Transactions;

public sealed class FeeRuleTests
{
    [Fact]
    public void Calculate_PercentagePlusFlat_RoundsHalfAwayFromZero()
    {
        var rule = new FeeRule(150, 100, CapMinorUnits: null); // 1.5% + 100
        // 1_000 × 1.5% = 15; + 100 = 115
        rule.Calculate(Money.FromMinorUnits(1_000, Currency.NGN)).MinorUnits.ShouldBe(115);
        // 333 × 1.5% = 4.995 → 5; + 100 = 105
        rule.Calculate(Money.FromMinorUnits(333, Currency.NGN)).MinorUnits.ShouldBe(105);
    }

    [Fact]
    public void Calculate_AppliesCap()
    {
        var rule = new FeeRule(1_500, 0, CapMinorUnits: 200); // 15% capped at 200
        rule.Calculate(Money.FromMinorUnits(10_000, Currency.NGN)).MinorUnits.ShouldBe(200);
        rule.Calculate(Money.FromMinorUnits(100, Currency.NGN)).MinorUnits.ShouldBe(15);
    }

    [Fact]
    public void Free_AlwaysChargesZero()
    {
        FeeRule.Free.Calculate(Money.FromMinorUnits(99_999_999, Currency.NGN)).IsZero.ShouldBeTrue();
    }

    [Theory]
    [InlineData(-1, 0, null, false)]
    [InlineData(10_001, 0, null, false)]
    [InlineData(0, -1, null, false)]
    [InlineData(0, 0, -1L, false)]
    [InlineData(0, 0, null, true)]
    [InlineData(10_000, 0, 0L, true)]
    public void IsValid_EnforcesBounds(int bps, long flat, long? cap, bool valid) =>
        new FeeRule(bps, flat, cap).IsValid.ShouldBe(valid);
}
