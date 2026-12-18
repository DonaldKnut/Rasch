using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.UnitTests.Monetary;

public sealed class CurrencyTests
{
    [Theory]
    [InlineData("NGN", 2)]
    [InlineData("ngn", 2)]
    [InlineData(" USD ", 2)]
    [InlineData("USDC", 6)]
    public void FromCode_ResolvesRegisteredCurrency(string code, int expectedMinorUnits)
    {
        Currency.FromCode(code).MinorUnits.ShouldBe(expectedMinorUnits);
    }

    [Theory]
    [InlineData("XYZ")]
    [InlineData("")]
    [InlineData(null)]
    public void FromCode_RejectsUnknownCurrency(string? code)
    {
        Should.Throw<UnsupportedCurrencyException>(() => Currency.FromCode(code!));
    }

    [Fact]
    public void FromCode_ReturnsTheSameRegisteredInstance()
    {
        Currency.FromCode("NGN").ShouldBeSameAs(Currency.NGN);
    }

    [Fact]
    public void DigitalAssets_AreDistinguishedFromFiat()
    {
        Currency.USDC.Kind.ShouldBe(CurrencyKind.DigitalAsset);
        Currency.NGN.Kind.ShouldBe(CurrencyKind.Fiat);
    }
}
