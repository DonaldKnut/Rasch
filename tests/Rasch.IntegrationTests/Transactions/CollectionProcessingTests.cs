using Rasch.IntegrationTests.Infrastructure;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Application;
using Rasch.Transactions.Contracts;
using Shouldly;

namespace Rasch.IntegrationTests.Transactions;

/// <summary>
/// Inbound credits (collections) post to the merchant's pending balance; settlement moves the net to available.
/// Default collection fee is 1.5% capped at 200 000 minor units.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class CollectionProcessingTests
{
    private readonly TransactionTestHarness _txn;

    public CollectionProcessingTests(RaschApiFactory factory)
    {
        _txn = new TransactionTestHarness(factory);
    }

    private static long ExpectedFee(long gross)
    {
        long percentage = (long)Math.Round(gross * 0.015m, MidpointRounding.AwayFromZero);
        return Math.Min(percentage, 200_000);
    }

    [Fact]
    public async Task InboundCredit_PostsToPending_AndSettlementMakesFundsAvailable()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        const long gross = 1_000_000;
        long fee = ExpectedFee(gross);
        long net = gross - fee;

        TransactionDto credit = await _txn.CreditAsync(businessId, gross);

        credit.Kind.ShouldBe(TransactionKind.Collection);
        credit.Status.ShouldBe(TransactionStatus.Succeeded);
        credit.Fee.MinorUnits.ShouldBe(fee);
        (await _txn.PendingAsync(businessId)).ShouldBe(net);
        (await _txn.AvailableAsync(businessId)).ShouldBe(0);

        TransactionDetailDto beforeSettle = await _txn.DetailAsync(credit.Id);
        beforeSettle.History.Select(h => h.To).ShouldBe(
            [TransactionStatus.Created, TransactionStatus.Processing, TransactionStatus.Succeeded]);
        beforeSettle.LedgerTransactionId.ShouldNotBeNull();
        beforeSettle.SettlementLedgerTransactionId.ShouldBeNull();

        Result<TransactionDto> settled = await _txn.WithProcessorAsync(p => p.SettleCollectionAsync(credit.Id, TransactionTestHarness.Ct));
        settled.Value.Status.ShouldBe(TransactionStatus.Settled);

        (await _txn.PendingAsync(businessId)).ShouldBe(0);
        (await _txn.AvailableAsync(businessId)).ShouldBe(net);
        (await _txn.DetailAsync(credit.Id)).SettlementLedgerTransactionId.ShouldNotBeNull();

        Result<TransactionDto> replay = await _txn.WithProcessorAsync(p => p.SettleCollectionAsync(credit.Id, TransactionTestHarness.Ct));
        replay.Value.Status.ShouldBe(TransactionStatus.Settled);
        replay.Value.WasReplayed.ShouldBeTrue();
        (await _txn.AvailableAsync(businessId)).ShouldBe(net);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task ProviderReference_ReplaysSameCredit_AndRejectsDifferentAmount()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        string providerReference = $"in_{Guid.NewGuid():N}";

        TransactionDto first = await _txn.CreditAsync(businessId, 500_000, providerReference);
        TransactionDto second = await _txn.CreditAsync(businessId, 500_000, providerReference);
        Result<TransactionDto> different = await _txn.TryCreditAsync(businessId, 500_001, providerReference);

        second.Id.ShouldBe(first.Id);
        second.WasReplayed.ShouldBeTrue();
        different.Error!.Code.ShouldBe(TransactionErrorCodes.IdempotencyKeyReused);
        (await _txn.PendingAsync(businessId)).ShouldBe(500_000 - ExpectedFee(500_000));
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task ConcurrentDuplicateCredits_CreateOneTransactionAndOnePosting()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        string providerReference = $"in_{Guid.NewGuid():N}";
        const long gross = 750_000;

        Result<TransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => _txn.TryCreditAsync(businessId, gross, providerReference)));

        results.ShouldAllBe(r => r.IsSuccess);
        results.Select(r => r.Value.Id).Distinct().ShouldHaveSingleItem();
        (await _txn.PendingAsync(businessId)).ShouldBe(gross - ExpectedFee(gross));
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task FeeCap_Applies_AndFeeOnlyCollection_SettlesWithoutMovingNet()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        // 20_000_000 × 1.5% = 300_000, capped at 200_000.
        TransactionDto capped = await _txn.CreditAsync(businessId, 20_000_000);
        capped.Fee.MinorUnits.ShouldBe(200_000);
        (await _txn.PendingAsync(businessId)).ShouldBe(20_000_000 - 200_000);

        (await _txn.WithPricingAsync(p => p.SetAsync(businessId, "collection", new SetFeeScheduleRequest(10_000, 0, null), TransactionTestHarness.Ct)))
            .IsSuccess.ShouldBeTrue();

        TransactionDto feeOnly = await _txn.CreditAsync(businessId, 50_000);
        feeOnly.Fee.MinorUnits.ShouldBe(50_000);
        feeOnly.Status.ShouldBe(TransactionStatus.Succeeded);

        Result<TransactionDto> settled = await _txn.WithProcessorAsync(p => p.SettleCollectionAsync(feeOnly.Id, TransactionTestHarness.Ct));
        settled.Value.Status.ShouldBe(TransactionStatus.Settled);
        (await _txn.DetailAsync(feeOnly.Id)).SettlementLedgerTransactionId.ShouldBeNull();
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task CannotSettle_APayout_OrMissingTransaction()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        long available = await _txn.FundAsync(businessId, 2_000_000);
        TransactionDto payout = await _txn.PayoutAsync(businessId, 10_000);
        available.ShouldBeGreaterThan(0);

        Result<TransactionDto> settlePayout = await _txn.WithProcessorAsync(p => p.SettleCollectionAsync(payout.Id, TransactionTestHarness.Ct));
        settlePayout.Error!.Code.ShouldBe(TransactionErrorCodes.NotSettleable);

        Result<TransactionDto> missing = await _txn.WithProcessorAsync(p => p.SettleCollectionAsync(Guid.NewGuid(), TransactionTestHarness.Ct));
        missing.Error!.Code.ShouldBe(TransactionErrorCodes.NotFound);
    }

    [Fact]
    public async Task FeeOverride_ChangesPriceOfNewTransactions_NotExistingOnes()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        TransactionDto before = await _txn.CreditAsync(businessId, 100_000);
        before.Fee.MinorUnits.ShouldBe(ExpectedFee(100_000));

        (await _txn.WithPricingAsync(p => p.SetAsync(businessId, "collection", new SetFeeScheduleRequest(0, 1_000, null), TransactionTestHarness.Ct)))
            .IsSuccess.ShouldBeTrue();

        TransactionDto after = await _txn.CreditAsync(businessId, 100_000);
        after.Fee.MinorUnits.ShouldBe(1_000);

        IReadOnlyList<FeeScheduleDto> listed = (await _txn.WithPricingAsync(p => p.ListAsync(businessId, TransactionTestHarness.Ct))).Value;
        listed.Single(f => f.Kind == TransactionKind.Collection).IsOverride.ShouldBeTrue();
        listed.Single(f => f.Kind == TransactionKind.Payout).IsOverride.ShouldBeFalse();

        (await _txn.WithPricingAsync(p => p.RemoveAsync(businessId, "collection", TransactionTestHarness.Ct))).IsSuccess.ShouldBeTrue();
        TransactionDto restored = await _txn.CreditAsync(businessId, 100_000);
        restored.Fee.MinorUnits.ShouldBe(ExpectedFee(100_000));
    }
}
