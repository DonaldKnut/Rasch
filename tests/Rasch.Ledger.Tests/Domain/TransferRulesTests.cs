using Rasch.Ledger.Contracts;
using Rasch.Ledger.Domain;
using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.Ledger.Tests.Domain;

public sealed class TransferRulesTests
{
    private static readonly Currency Ngn = Currency.FromCode("NGN");
    private static readonly Currency Usd = Currency.FromCode("USD");
    private static readonly Guid A = Guid.CreateVersion7();
    private static readonly Guid B = Guid.CreateVersion7();
    private static readonly Guid C = Guid.CreateVersion7();

    [Fact]
    public void ValidateEntries_AcceptsBalancedMultiLegTransfer()
    {
        var result = TransferRules.ValidateEntries(
        [
            new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(10_000, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(9_850, Ngn)),
            new EntryRequest(C, EntrySide.Credit, Money.FromMinorUnits(150, Ngn)),
        ]);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void ValidateEntries_RejectsUnbalancedTransfer()
    {
        var result = TransferRules.ValidateEntries(
        [
            new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(10_000, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(9_999, Ngn)),
        ]);

        result.Error!.Code.ShouldBe(LedgerErrorCodes.Unbalanced);
    }

    [Fact]
    public void ValidateEntries_BalancesEachCurrencySeparately()
    {
        // Totals are equal in minor units but NGN and USD are not interchangeable.
        var result = TransferRules.ValidateEntries(
        [
            new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(500, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(500, Usd)),
        ]);

        result.Error!.Code.ShouldBe(LedgerErrorCodes.Unbalanced);
    }

    [Fact]
    public void ValidateEntries_AcceptsMultiCurrencyTransferBalancedPerCurrency()
    {
        var result = TransferRules.ValidateEntries(
        [
            new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(160_000, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(160_000, Ngn)),
            new EntryRequest(C, EntrySide.Debit, Money.FromMinorUnits(100, Usd)),
            new EntryRequest(A, EntrySide.Credit, Money.FromMinorUnits(100, Usd)),
        ]);

        result.IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValidateEntries_RejectsNonPositiveAmounts(long amount)
    {
        var result = TransferRules.ValidateEntries(
        [
            new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(amount, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(amount, Ngn)),
        ]);

        result.Error!.Code.ShouldBe(LedgerErrorCodes.InvalidRequest);
    }

    [Fact]
    public void ValidateEntries_RejectsSingleEntry()
    {
        TransferRules.ValidateEntries([new EntryRequest(A, EntrySide.Debit, Money.FromMinorUnits(1, Ngn))])
            .Error!.Code.ShouldBe(LedgerErrorCodes.InvalidRequest);
    }

    [Fact]
    public void ValidateEntries_RejectsUndefinedSide()
    {
        TransferRules.ValidateEntries(
        [
            new EntryRequest(A, (EntrySide)99, Money.FromMinorUnits(1, Ngn)),
            new EntryRequest(B, EntrySide.Credit, Money.FromMinorUnits(1, Ngn)),
        ]).Error!.Code.ShouldBe(LedgerErrorCodes.InvalidRequest);
    }

    [Theory]
    [InlineData("", "ref")]
    [InlineData("key", " ")]
    public void ValidateCommand_RequiresKeyAndReference(string key, string reference)
    {
        var request = new ReverseTransactionRequest(key, reference, Guid.CreateVersion7(), "reason");
        TransferRules.ValidateCommand(request).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void ValidateHold_RejectsSameAccountPastExpiryAndNonPositiveAmount()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Money amount = Money.FromMinorUnits(100, Ngn);

        TransferRules.ValidateHold(A, A, amount, now.AddMinutes(5), now).IsFailure.ShouldBeTrue();
        TransferRules.ValidateHold(A, B, amount, now, now).IsFailure.ShouldBeTrue();
        TransferRules.ValidateHold(A, B, Money.Zero(Ngn), now.AddMinutes(5), now).IsFailure.ShouldBeTrue();
        TransferRules.ValidateHold(A, B, amount, now.AddMinutes(5), now).IsSuccess.ShouldBeTrue();
    }
}
