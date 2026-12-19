using Rasch.IntegrationTests.Infrastructure;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Shouldly;

namespace Rasch.IntegrationTests.Transactions;

/// <summary>
/// Payouts end to end against the sandbox provider, whose behaviour is chosen by the destination account's last four
/// digits. Default payout fee is a flat 5 000 minor units.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PayoutProcessingTests
{
    private const long PayoutFee = 5_000;

    private readonly TransactionTestHarness _txn;

    public PayoutProcessingTests(RaschApiFactory factory)
    {
        _txn = new TransactionTestHarness(factory);
    }

    private async Task<(Guid BusinessId, long Available)> FundedBusinessAsync(long gross = 2_000_000)
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        long available = await _txn.FundAsync(businessId, gross);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available);
        return (businessId, available);
    }

    [Fact]
    public async Task Payout_ReservesFunds_ThenSucceedsAndPostsBalancedEntries()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 500_000);

        payout.Status.ShouldBe(TransactionStatus.Submitted);
        payout.Fee.MinorUnits.ShouldBe(PayoutFee);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 500_000 - PayoutFee);

        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Succeeded);

        TransactionDetailDto detail = await _txn.DetailAsync(payout.Id);
        detail.History.Select(h => h.To).ShouldBe(
            [TransactionStatus.Created, TransactionStatus.Submitted, TransactionStatus.Processing, TransactionStatus.Succeeded]);
        detail.Attempts.ShouldHaveSingleItem().Status.ShouldBe(ProviderAttemptStatus.Succeeded);
        detail.HoldLedgerTransactionId.ShouldNotBeNull();
        detail.LedgerTransactionId.ShouldNotBeNull();
        detail.NextActionAt.ShouldBeNull();
        _txn.Sandbox.SubmissionCount(detail.Attempts[0].RequestReference).ShouldBe(1);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 500_000 - PayoutFee);

        // Resuming a finished payout is a no-op.
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Succeeded);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 500_000 - PayoutFee);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task InsufficientFunds_FailsWithoutReserving_AndReplaysTheSameOutcome()
    {
        Guid businessId = await _txn.CreateBusinessAsync();
        string key = $"key-{Guid.NewGuid():N}";

        TransactionDto payout = await _txn.PayoutAsync(businessId, 100_000, idempotencyKey: key);

        payout.Status.ShouldBe(TransactionStatus.Failed);
        payout.FailureCode.ShouldBe(TransactionFailureCodes.InsufficientFunds);
        (await _txn.DetailAsync(payout.Id)).HoldLedgerTransactionId.ShouldBeNull();

        TransactionDto replay = await _txn.PayoutAsync(businessId, 100_000, idempotencyKey: key);
        replay.Id.ShouldBe(payout.Id);
        replay.Status.ShouldBe(TransactionStatus.Failed);
        replay.WasReplayed.ShouldBeTrue();
    }

    [Fact]
    public async Task IdempotencyKey_ReplaysSameRequest_AndRejectsDifferentOne()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();
        string key = $"key-{Guid.NewGuid():N}";

        TransactionDto first = await _txn.PayoutAsync(businessId, 100_000, idempotencyKey: key);
        TransactionDto second = await _txn.PayoutAsync(businessId, 100_000, idempotencyKey: key);
        Result<TransactionDto> different = await _txn.TryPayoutAsync(businessId, 100_001, idempotencyKey: key);

        second.Id.ShouldBe(first.Id);
        second.WasReplayed.ShouldBeTrue();
        different.Error!.Code.ShouldBe(TransactionErrorCodes.IdempotencyKeyReused);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 100_000 - PayoutFee);
    }

    [Fact]
    public async Task MerchantReference_IsUniquePerBusiness()
    {
        (Guid businessId, _) = await FundedBusinessAsync();
        string reference = $"inv-{Guid.NewGuid():N}";

        (await _txn.TryPayoutAsync(businessId, 10_000, reference: reference)).IsSuccess.ShouldBeTrue();
        Result<TransactionDto> duplicate = await _txn.TryPayoutAsync(businessId, 10_000, reference: reference);

        duplicate.Error!.Code.ShouldBe(TransactionErrorCodes.DuplicateReference);
    }

    [Fact]
    public async Task ConcurrentDuplicates_CreateOneTransactionAndOneHold()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();
        string key = $"key-{Guid.NewGuid():N}";

        Result<TransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => _txn.TryPayoutAsync(businessId, 200_000, idempotencyKey: key)));

        results.ShouldAllBe(r => r.IsSuccess);
        results.Select(r => r.Value.Id).Distinct().ShouldHaveSingleItem();
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 200_000 - PayoutFee);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task ProviderRejection_FailsThePayoutAndReleasesFunds()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876540000");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Failed);

        TransactionDetailDto detail = await _txn.DetailAsync(payout.Id);
        detail.Transaction.FailureCode.ShouldBe(TransactionFailureCodes.ProviderRejected);
        detail.Attempts.ShouldHaveSingleItem().Status.ShouldBe(ProviderAttemptStatus.Failed);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task Timeout_IsUnknown_FundsStayHeld_UntilInquiryConfirmsSuccess()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876541111");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Unknown);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 300_000 - PayoutFee);

        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Succeeded);

        TransactionDetailDto detail = await _txn.DetailAsync(payout.Id);
        ProviderAttemptDto attempt = detail.Attempts.ShouldHaveSingleItem();
        attempt.InquiryCount.ShouldBe(1);
        _txn.Sandbox.SubmissionCount(attempt.RequestReference).ShouldBe(1);
        detail.History.Select(h => h.To).ShouldContain(TransactionStatus.Unknown);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 300_000 - PayoutFee);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task Timeout_ThenInquiryReportsFailure_ReleasesFunds()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876542222");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Unknown);
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Failed);

        (await _txn.AvailableAsync(businessId)).ShouldBe(available);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task PendingAtProvider_StaysProcessing_UntilInquirySucceeds()
    {
        (Guid businessId, _) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876543333");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Processing);
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Succeeded);
    }

    [Fact]
    public async Task ProviderException_IsNeverTreatedAsFailure()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876545555");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Unknown);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 300_000 - PayoutFee);

        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Succeeded);
    }

    [Fact]
    public async Task UnresolvableOutcome_EscalatesToOperators_WithoutReleasingOrResending()
    {
        (Guid businessId, long available) = await FundedBusinessAsync();

        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876544444");
        for (int i = 0; i <= RaschApiFactory.TransactionInquiriesBeforeAttention; i++)
        {
            (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Unknown);
        }

        TransactionDetailDto detail = await _txn.DetailAsync(payout.Id);
        detail.Transaction.RequiresAttention.ShouldBeTrue();
        detail.AttentionReason.ShouldBe("provider_outcome_unresolved");
        detail.NextActionAt.ShouldNotBeNull();
        ProviderAttemptDto attempt = detail.Attempts.ShouldHaveSingleItem();
        _txn.Sandbox.SubmissionCount(attempt.RequestReference).ShouldBe(1);
        (await _txn.AvailableAsync(businessId)).ShouldBe(available - 300_000 - PayoutFee);
        (await _txn.CountAuditAsync(payout.Id, "transactions.attention_required")).ShouldBe(1);
    }

    [Fact]
    public async Task ProviderReport_ResolvesPendingPayout_AndContradictionIsFlaggedNotApplied()
    {
        (Guid businessId, _) = await FundedBusinessAsync();
        TransactionDto payout = await _txn.PayoutAsync(businessId, 300_000, accountNumber: "9876543333");
        (await _txn.ResumeAsync(payout.Id)).ShouldBe(TransactionStatus.Processing);
        string reference = (await _txn.DetailAsync(payout.Id)).Attempts[0].RequestReference;

        Result<TransactionDto> succeeded = await _txn.WithProcessorAsync(p => p.ApplyProviderReportAsync(
            new ProviderReport("sandbox", reference, ProviderOutcome.Succeeded, "sbx_webhook"), TransactionTestHarness.Ct));
        succeeded.Value.Status.ShouldBe(TransactionStatus.Succeeded);

        Result<TransactionDto> contradiction = await _txn.WithProcessorAsync(p => p.ApplyProviderReportAsync(
            new ProviderReport("sandbox", reference, ProviderOutcome.Failed, null, "reversed"), TransactionTestHarness.Ct));
        contradiction.Value.Status.ShouldBe(TransactionStatus.Succeeded);
        contradiction.Value.RequiresAttention.ShouldBeTrue();

        Result<TransactionDto> unknownReference = await _txn.WithProcessorAsync(p => p.ApplyProviderReportAsync(
            new ProviderReport("sandbox", "rsh_does_not_exist", ProviderOutcome.Succeeded), TransactionTestHarness.Ct));
        unknownReference.Error!.Code.ShouldBe(TransactionErrorCodes.AttemptNotFound);
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task ConcurrentWorkers_SendEachPayoutExactlyOnce()
    {
        (Guid businessId, long available) = await FundedBusinessAsync(5_000_000);
        List<TransactionDto> payouts = [];
        for (int i = 0; i < 6; i++)
        {
            payouts.Add(await _txn.PayoutAsync(businessId, 100_000));
        }

        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => _txn.WithEngineAsync(e => e.ProcessDueAsync(50, TransactionTestHarness.Ct))));

        foreach (TransactionDto payout in payouts)
        {
            TransactionDetailDto detail = await _txn.DetailAsync(payout.Id);
            detail.Transaction.Status.ShouldBe(TransactionStatus.Succeeded);
            _txn.Sandbox.SubmissionCount(detail.Attempts.ShouldHaveSingleItem().RequestReference).ShouldBe(1);
        }

        (await _txn.AvailableAsync(businessId)).ShouldBe(available - (6 * (100_000 + PayoutFee)));
        await _txn.AssertLedgerHealthyAsync();
    }

    [Fact]
    public async Task Validation_RejectsBadRequestsBeforeAnythingIsRecorded()
    {
        (Guid businessId, _) = await FundedBusinessAsync();

        (await _txn.TryPayoutAsync(businessId, 0)).Error!.Code.ShouldBe(TransactionErrorCodes.AmountOutOfRange);
        (await _txn.TryPayoutAsync(businessId, 2_000_000_000)).Error!.Code.ShouldBe(TransactionErrorCodes.AmountOutOfRange);
        (await _txn.TryPayoutAsync(businessId, 10_000, accountNumber: "12AB")).Error!.Code.ShouldBe(TransactionErrorCodes.InvalidRequest);
        (await _txn.TryPayoutAsync(businessId, 10_000, reference: "txn_mine")).Error!.Code.ShouldBe(TransactionErrorCodes.InvalidRequest);
        (await _txn.TryPayoutAsync(businessId, 10_000, idempotencyKey: "has space")).Error!.Code.ShouldBe(TransactionErrorCodes.InvalidRequest);
        (await _txn.TryPayoutAsync(businessId, 10_000, currency: Rasch.SharedKernel.Monetary.Currency.GHS)).Error!.Code
            .ShouldBe(TransactionErrorCodes.CurrencyNotSupported);
        (await _txn.TryPayoutAsync(Guid.NewGuid(), 10_000)).Error!.Code.ShouldBe(TransactionErrorCodes.BusinessNotFound);
    }
}
