using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Shouldly;
using static Rasch.IntegrationTests.Ledger.LedgerTestHarness;

namespace Rasch.IntegrationTests.Ledger;

/// <summary>Holds (two-phase transfers), reversals, account status rules, statements and integrity monitoring.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class LedgerLifecycleTests
{
    private readonly LedgerTestHarness _ledger;

    public LedgerLifecycleTests(RaschApiFactory factory)
    {
        _ledger = new LedgerTestHarness(factory);
    }

    // ---- Holds -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Hold_ReservesFundsThenPartialPostReleasesRemainder()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);

        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 6_000, DateTimeOffset.UtcNow.AddHours(1))).Value;

        AccountBalanceDto held = await _ledger.BalanceAsync(merchant.Id);
        held.Posted.ShouldBe(Ngn100(10_000));
        held.Available.ShouldBe(Ngn100(4_000));
        (await _ledger.BalanceAsync(payable.Id)).Available.ShouldBe(Ngn100(0));

        string key = NewKey("post");
        LedgerTransactionDto posted = (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(
            new PostPendingTransferRequest(key, key, hold.Id, Ngn100(4_500)), Ct))).Value;

        posted.Kind.ShouldBe(LedgerTransactionKind.PostPending);
        posted.PendingTransactionId.ShouldBe(hold.Id);

        AccountBalanceDto after = await _ledger.BalanceAsync(merchant.Id);
        after.Posted.ShouldBe(Ngn100(5_500));
        after.Available.ShouldBe(Ngn100(5_500));
        after.DebitsPending.ShouldBe(Ngn100(0));
        (await _ledger.BalanceAsync(payable.Id)).Posted.ShouldBe(Ngn100(4_500));

        PendingTransferDto pending = (await _ledger.WithLedgerAsync(l => l.GetPendingTransferAsync(hold.Id, Ct))).Value;
        pending.Status.ShouldBe(PendingTransferStatus.Posted);
        pending.PostedAmount.ShouldBe(Ngn100(4_500));
        pending.ResolvedByTransactionId.ShouldBe(posted.Id);

        string secondKey = NewKey("post");
        (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(new PostPendingTransferRequest(secondKey, secondKey, hold.Id), Ct)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.PendingAlreadyResolved);
        (await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct))).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public async Task Hold_CannotExceedAvailableFunds()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(1_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);

        (await CreateHoldAsync(merchant.Id, payable.Id, 1_001, DateTimeOffset.UtcNow.AddHours(1)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.InsufficientFunds);
    }

    [Fact]
    public async Task PostPending_CannotPostMoreThanHeld()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 1_000, DateTimeOffset.UtcNow.AddHours(1))).Value;
        string key = NewKey();

        (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(new PostPendingTransferRequest(key, key, hold.Id, Ngn100(1_001)), Ct)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.AmountExceedsPending);
        (await _ledger.BalanceAsync(merchant.Id)).DebitsPending.ShouldBe(Ngn100(1_000));
    }

    [Fact]
    public async Task Void_ReleasesHoldAndIsIdempotent()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 3_000, DateTimeOffset.UtcNow.AddHours(1))).Value;

        var request = new VoidPendingTransferRequest(hold.Id, "customer cancelled");
        (await _ledger.WithLedgerAsync(l => l.VoidPendingTransferAsync(request, Ct))).Value.Status.ShouldBe(PendingTransferStatus.Voided);
        (await _ledger.WithLedgerAsync(l => l.VoidPendingTransferAsync(request, Ct))).Value.Status.ShouldBe(PendingTransferStatus.Voided);

        AccountBalanceDto balance = await _ledger.BalanceAsync(merchant.Id);
        balance.Available.ShouldBe(Ngn100(10_000));
        balance.DebitsPending.ShouldBe(Ngn100(0));

        string key = NewKey();
        (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(new PostPendingTransferRequest(key, key, hold.Id), Ct)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.PendingAlreadyResolved);
    }

    [Fact]
    public async Task ConcurrentPostAndVoid_ExactlyOneWins()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 2_000, DateTimeOffset.UtcNow.AddHours(1))).Value;

        Task<bool>[] attempts = Enumerable.Range(0, 10).Select(i => Task.Run(async () =>
        {
            if (i % 2 == 0)
            {
                string key = NewKey();
                return (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(new PostPendingTransferRequest(key, key, hold.Id), Ct))).IsSuccess;
            }

            Result<PendingTransferDto> voided = await _ledger.WithLedgerAsync(l => l.VoidPendingTransferAsync(new VoidPendingTransferRequest(hold.Id, "race"), Ct));
            return voided.IsSuccess;
        }, Ct)).ToArray();

        await Task.WhenAll(attempts);

        PendingTransferDto final = (await _ledger.WithLedgerAsync(l => l.GetPendingTransferAsync(hold.Id, Ct))).Value;
        AccountBalanceDto balance = await _ledger.BalanceAsync(merchant.Id);
        balance.DebitsPending.ShouldBe(Ngn100(0));
        balance.Posted.ShouldBe(final.Status == PendingTransferStatus.Posted ? Ngn100(8_000) : Ngn100(10_000));
        (await _ledger.ScalarAsync("SELECT count(*) FROM ledger.journal_transactions WHERE pending_transaction_id = $1", hold.Id))
            .ShouldBe(final.Status == PendingTransferStatus.Posted ? 1 : 0);
        (await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct))).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public async Task ExpiredHold_IsReleasedByExpiryJobAndCannotBePosted()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        var clock = new ManualClock(DateTimeOffset.UtcNow);

        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 4_000, clock.GetUtcNow().AddSeconds(30))).Value;
        clock.Advance(TimeSpan.FromMinutes(1));

        int expired = await _ledger.WithClockAsync(clock, ledger => ledger.ExpireDuePendingTransfersAsync(1_000, Ct));
        expired.ShouldBeGreaterThanOrEqualTo(1);

        (await _ledger.WithLedgerAsync(l => l.GetPendingTransferAsync(hold.Id, Ct))).Value.Status.ShouldBe(PendingTransferStatus.Expired);
        (await _ledger.BalanceAsync(merchant.Id)).Available.ShouldBe(Ngn100(10_000));

        string key = NewKey();
        (await _ledger.WithLedgerAsync(l => l.PostPendingTransferAsync(new PostPendingTransferRequest(key, key, hold.Id), Ct)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.PendingExpired);
    }

    [Fact]
    public async Task PostingAfterExpiry_ReleasesHoldInsteadOfPosting()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(10_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        var clock = new ManualClock(DateTimeOffset.UtcNow);

        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 4_000, clock.GetUtcNow().AddSeconds(30))).Value;
        clock.Advance(TimeSpan.FromMinutes(1));

        string key = NewKey();
        Result<LedgerTransactionDto> result = await _ledger.WithClockAsync(clock,
            ledger => ledger.PostPendingTransferAsync(new PostPendingTransferRequest(key, key, hold.Id), Ct));

        result.Error!.Code.ShouldBe(LedgerErrorCodes.PendingExpired);
        (await _ledger.WithLedgerAsync(l => l.GetPendingTransferAsync(hold.Id, Ct))).Value.Status.ShouldBe(PendingTransferStatus.Expired);
        (await _ledger.BalanceAsync(merchant.Id)).Available.ShouldBe(Ngn100(10_000));
        (await _ledger.BalanceAsync(payable.Id)).Posted.ShouldBe(Ngn100(0));
    }

    // ---- Reversals ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Reversal_RestoresBalancesAndCanOnlyHappenOnce()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerTransactionDto original = (await _ledger.TransferAsync(bank.Id, merchant.Id, 2_500)).Value;

        LedgerTransactionDto reversal = (await ReverseAsync(original.Id)).Value;

        reversal.Kind.ShouldBe(LedgerTransactionKind.Reversal);
        reversal.ReversesTransactionId.ShouldBe(original.Id);
        reversal.Entries.Single(e => e.AccountId == merchant.Id).Side.ShouldBe(EntrySide.Debit);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(0));
        (await _ledger.BalanceAsync(bank.Id)).Posted.ShouldBe(Ngn100(0));

        // The original stays in the journal untouched: corrections are additive.
        (await _ledger.WithLedgerAsync(l => l.GetTransactionAsync(original.Id, Ct))).Value.Entries.Count.ShouldBe(2);

        (await ReverseAsync(original.Id)).Error!.Code.ShouldBe(LedgerErrorCodes.AlreadyReversed);
        (await ReverseAsync(reversal.Id)).Error!.Code.ShouldBe(LedgerErrorCodes.NotReversible);
    }

    [Fact]
    public async Task ConcurrentReversals_OnlyOneSucceeds()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerTransactionDto original = (await _ledger.TransferAsync(bank.Id, merchant.Id, 900)).Value;

        Result<LedgerTransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => Task.Run(() => ReverseAsync(original.Id), Ct)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == LedgerErrorCodes.AlreadyReversed);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(0));
    }

    [Fact]
    public async Task Reversal_IsRefusedWhenItWouldOverdrawAccount()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        LedgerTransactionDto credit = (await _ledger.TransferAsync(bank.Id, merchant.Id, 1_000)).Value;
        (await _ledger.TransferAsync(merchant.Id, payable.Id, 1_000)).IsSuccess.ShouldBeTrue();

        (await ReverseAsync(credit.Id)).Error!.Code.ShouldBe(LedgerErrorCodes.InsufficientFunds);
    }

    [Fact]
    public async Task PendingTransaction_CannotBeReversed()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(1_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        LedgerTransactionDto hold = (await CreateHoldAsync(merchant.Id, payable.Id, 500, DateTimeOffset.UtcNow.AddHours(1))).Value;

        (await ReverseAsync(hold.Id)).Error!.Code.ShouldBe(LedgerErrorCodes.NotReversible);
    }

    // ---- Account status ----------------------------------------------------------------------------------------

    [Fact]
    public async Task FrozenAccount_RejectsTransfersButAcceptsReversals()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerTransactionDto suspicious = (await _ledger.TransferAsync(bank.Id, merchant.Id, 5_000)).Value;

        (await _ledger.WithLedgerAsync(l => l.FreezeAccountAsync(merchant.Id, "fraud review", Ct))).Value.Status.ShouldBe(AccountStatus.Frozen);

        (await _ledger.TransferAsync(bank.Id, merchant.Id, 1)).Error!.Code.ShouldBe(LedgerErrorCodes.AccountNotActive);
        (await ReverseAsync(suspicious.Id)).IsSuccess.ShouldBeTrue();

        (await _ledger.WithLedgerAsync(l => l.UnfreezeAccountAsync(merchant.Id, "review cleared", Ct))).Value.Status.ShouldBe(AccountStatus.Active);
        (await _ledger.TransferAsync(bank.Id, merchant.Id, 1)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Close_RequiresEmptyAccountAndClosedAccountRejectsActivity()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(700);

        (await _ledger.WithLedgerAsync(l => l.CloseAccountAsync(merchant.Id, "offboarded", Ct)))
            .Error!.Code.ShouldBe(LedgerErrorCodes.AccountNotEmpty);

        (await _ledger.TransferAsync(merchant.Id, bank.Id, 700)).IsSuccess.ShouldBeTrue();
        (await _ledger.WithLedgerAsync(l => l.CloseAccountAsync(merchant.Id, "offboarded", Ct))).Value.Status.ShouldBe(AccountStatus.Closed);

        (await _ledger.TransferAsync(bank.Id, merchant.Id, 1)).Error!.Code.ShouldBe(LedgerErrorCodes.AccountNotActive);
    }

    [Fact]
    public async Task OpenAccount_RejectsDuplicateCode()
    {
        string code = $"test:duplicate:{Guid.NewGuid():N}";
        var request = new OpenAccountRequest(code, "First", AccountType.Liability, Ngn);

        (await _ledger.WithLedgerAsync(l => l.OpenAccountAsync(request, Ct))).IsSuccess.ShouldBeTrue();
        (await _ledger.WithLedgerAsync(l => l.OpenAccountAsync(request, Ct))).Error!.Code.ShouldBe(LedgerErrorCodes.AccountCodeTaken);
        (await _ledger.WithLedgerAsync(l => l.GetAccountByCodeAsync(code, Ct))).Value.Name.ShouldBe("First");
    }

    // ---- Reporting ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Statement_PagesThroughEntriesInOrder()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        for (int i = 1; i <= 5; i++)
        {
            (await _ledger.TransferAsync(bank.Id, merchant.Id, i * 100)).IsSuccess.ShouldBeTrue();
        }

        AccountStatementDto first = (await _ledger.WithReportingAsync(r => r.GetStatementAsync(merchant.Id, 3, null, Ct))).Value;
        AccountStatementDto second = (await _ledger.WithReportingAsync(r => r.GetStatementAsync(merchant.Id, 3, first.NextCursor, Ct))).Value;

        first.Lines.Select(l => l.Amount.MinorUnits).ShouldBe([100, 200, 300]);
        first.NextCursor.ShouldNotBeNull();
        second.Lines.Select(l => l.Amount.MinorUnits).ShouldBe([400, 500]);
        second.NextCursor.ShouldBeNull();
    }

    [Fact]
    public async Task IntegrityCheck_DetectsBalanceThatDriftedFromJournal()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(1_000);

        await _ledger.ScalarAsync("UPDATE ledger.account_balances SET credits_posted = credits_posted + 1 WHERE account_id = $1 RETURNING 0", merchant.Id);
        try
        {
            LedgerIntegrityReportDto report = await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct));

            report.IsHealthy.ShouldBeFalse();
            BalanceDriftDto drift = report.BalanceDrifts.Single(d => d.AccountId == merchant.Id);
            drift.StoredCreditsPosted.ShouldBe(1_001);
            drift.ExpectedCreditsPosted.ShouldBe(1_000);
        }
        finally
        {
            await _ledger.ScalarAsync("UPDATE ledger.account_balances SET credits_posted = credits_posted - 1 WHERE account_id = $1 RETURNING 0", merchant.Id);
        }

        (await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct))).IsHealthy.ShouldBeTrue();
    }

    private Task<Result<LedgerTransactionDto>> CreateHoldAsync(Guid debitAccountId, Guid creditAccountId, long amount, DateTimeOffset expiresAt)
    {
        string key = NewKey("hold");
        return _ledger.WithLedgerAsync(l => l.CreatePendingTransferAsync(
            new CreatePendingTransferRequest(key, key, "test.hold", debitAccountId, creditAccountId, Money.FromMinorUnits(amount, Ngn), expiresAt), Ct));
    }

    private Task<Result<LedgerTransactionDto>> ReverseAsync(Guid transactionId)
    {
        string key = NewKey("reverse");
        return _ledger.WithLedgerAsync(l => l.ReverseTransactionAsync(new ReverseTransactionRequest(key, key, transactionId, "test correction"), Ct));
    }
}
