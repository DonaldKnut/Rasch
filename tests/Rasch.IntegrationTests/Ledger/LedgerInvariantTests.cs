using Npgsql;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Shouldly;
using static Rasch.IntegrationTests.Ledger.LedgerTestHarness;

namespace Rasch.IntegrationTests.Ledger;

/// <summary>
/// The Phase 2 acceptance guarantees, proven against real PostgreSQL:
/// every journal balances; duplicates have no extra effect; concurrency cannot corrupt balances;
/// failures leave no partial entries; posted entries cannot be modified; currency mismatches are rejected.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class LedgerInvariantTests
{
    private readonly LedgerTestHarness _ledger;

    public LedgerInvariantTests(RaschApiFactory factory)
    {
        _ledger = new LedgerTestHarness(factory);
    }

    // ---- Every posted journal balances -------------------------------------------------------------------------

    [Fact]
    public async Task PostTransfer_RecordsBalancedEntriesAndUpdatesBalances()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerAccountDto fees = await _ledger.OpenAsync(AccountType.Revenue);

        string key = NewKey("capture");
        Result<LedgerTransactionDto> result = await _ledger.WithLedgerAsync(l => l.PostTransferAsync(
            new PostTransferRequest(key, key, "payment.capture",
            [
                new(bank.Id, EntrySide.Debit, Ngn100(100_000)),
                new(merchant.Id, EntrySide.Credit, Ngn100(98_500)),
                new(fees.Id, EntrySide.Credit, Ngn100(1_500)),
            ],
            "Card payment", new Dictionary<string, string> { ["payment_id"] = "pay_1" }),
            Ct));

        LedgerTransactionDto transaction = result.Value;
        transaction.WasReplayed.ShouldBeFalse();
        transaction.Entries.Count.ShouldBe(3);
        transaction.Entries.Where(e => e.Side == EntrySide.Debit).Sum(e => e.Amount.MinorUnits)
            .ShouldBe(transaction.Entries.Where(e => e.Side == EntrySide.Credit).Sum(e => e.Amount.MinorUnits));

        (await _ledger.BalanceAsync(bank.Id)).Posted.ShouldBe(Ngn100(100_000));
        (await _ledger.BalanceAsync(merchant.Id)).Available.ShouldBe(Ngn100(98_500));
        (await _ledger.BalanceAsync(fees.Id)).Posted.ShouldBe(Ngn100(1_500));

        LedgerTransactionDto reloaded = (await _ledger.WithLedgerAsync(l => l.GetTransactionAsync(transaction.Id, Ct))).Value;
        reloaded.Entries.Select(e => e.Id).ShouldBe(transaction.Entries.Select(e => e.Id));
    }

    [Fact]
    public async Task PostTransfer_UnbalancedRequestIsRejectedBeforeTouchingTheDatabase()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        string key = NewKey();

        Result<LedgerTransactionDto> result = await _ledger.WithLedgerAsync(l => l.PostTransferAsync(
            new PostTransferRequest(key, key, "test", [new(bank.Id, EntrySide.Debit, Ngn100(100)), new(merchant.Id, EntrySide.Credit, Ngn100(99))]),
            Ct));

        result.Error!.Code.ShouldBe(LedgerErrorCodes.Unbalanced);
        (await _ledger.ScalarAsync("SELECT count(*) FROM ledger.journal_transactions WHERE reference = $1", key)).ShouldBe(0);
    }

    [Fact]
    public async Task Database_RejectsUnbalancedJournalEvenWhenApplicationCodeIsBypassed()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);

        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Ct);
        Guid transactionId = await InsertTransactionAsync(connection, transaction);
        await InsertEntryAsync(connection, transaction, transactionId, bank.Id, "Debit", 100, "NGN");
        await InsertEntryAsync(connection, transaction, transactionId, merchant.Id, "Credit", 99, "NGN");

        PostgresException error = await Should.ThrowAsync<PostgresException>(() => transaction.CommitAsync(Ct));
        error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Database_RejectsJournalWithASingleEntry()
    {
        (LedgerAccountDto bank, _) = await _ledger.FundedMerchantAsync(0);

        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Ct);
        Guid transactionId = await InsertTransactionAsync(connection, transaction);
        await InsertEntryAsync(connection, transaction, transactionId, bank.Id, "Debit", 100, "NGN");

        PostgresException error = await Should.ThrowAsync<PostgresException>(() => transaction.CommitAsync(Ct));
        error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task RandomizedTransfers_KeepTrialBalanceAndJournalInAgreement()
    {
        var random = new Random(20261218);
        LedgerAccountDto[] accounts =
        [
            await _ledger.OpenAsync(AccountType.Asset, allowNegativeBalance: true),
            await _ledger.OpenAsync(AccountType.Asset, allowNegativeBalance: true),
            await _ledger.OpenAsync(AccountType.Liability, allowNegativeBalance: true),
            await _ledger.OpenAsync(AccountType.Liability, allowNegativeBalance: true),
            await _ledger.OpenAsync(AccountType.Revenue, allowNegativeBalance: true),
        ];

        var expectedNet = accounts.ToDictionary(a => a.Id, _ => 0L);
        for (int i = 0; i < 150; i++)
        {
            int debit = random.Next(accounts.Length);
            int credit = (debit + 1 + random.Next(accounts.Length - 1)) % accounts.Length;
            long amount = random.NextInt64(1, 5_000_000);

            (await _ledger.TransferAsync(accounts[debit].Id, accounts[credit].Id, amount)).IsSuccess.ShouldBeTrue();
            expectedNet[accounts[debit].Id] += amount;
            expectedNet[accounts[credit].Id] -= amount;
        }

        foreach (LedgerAccountDto account in accounts)
        {
            AccountBalanceDto balance = await _ledger.BalanceAsync(account.Id);
            (balance.DebitsPosted.MinorUnits - balance.CreditsPosted.MinorUnits).ShouldBe(expectedNet[account.Id]);
        }

        expectedNet.Values.Sum().ShouldBe(0);

        TrialBalanceDto trialBalance = await _ledger.WithReportingAsync(r => r.GetTrialBalanceAsync(Ngn, Ct));
        trialBalance.IsBalanced.ShouldBeTrue();

        LedgerIntegrityReportDto integrity = await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct));
        integrity.IsHealthy.ShouldBeTrue();
    }

    // ---- Duplicate requests do not duplicate financial effects -------------------------------------------------

    [Fact]
    public async Task SameIdempotencyKey_ReplaysOriginalResultWithoutSecondEffect()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        string key = NewKey();

        LedgerTransactionDto first = (await _ledger.TransferAsync(bank.Id, merchant.Id, 5_000, idempotencyKey: key)).Value;
        LedgerTransactionDto second = (await _ledger.TransferAsync(bank.Id, merchant.Id, 5_000, idempotencyKey: key)).Value;

        second.Id.ShouldBe(first.Id);
        second.WasReplayed.ShouldBeTrue();
        second.Entries.Select(e => e.Id).ShouldBe(first.Entries.Select(e => e.Id));
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(5_000));
    }

    [Fact]
    public async Task SameIdempotencyKeyWithDifferentPayload_IsRejected()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        string key = NewKey();

        (await _ledger.TransferAsync(bank.Id, merchant.Id, 5_000, idempotencyKey: key)).IsSuccess.ShouldBeTrue();
        Result<LedgerTransactionDto> reused = await _ledger.TransferAsync(bank.Id, merchant.Id, 6_000, idempotencyKey: key);

        reused.Error!.Code.ShouldBe(LedgerErrorCodes.IdempotencyKeyReused);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(5_000));
    }

    [Fact]
    public async Task ConcurrentDuplicates_ProduceExactlyOneFinancialEffect()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        string key = NewKey();

        Result<LedgerTransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => Task.Run(() => _ledger.TransferAsync(bank.Id, merchant.Id, 7_500, idempotencyKey: key), Ct)));

        results.ShouldAllBe(r => r.IsSuccess);
        results.Select(r => r.Value.Id).Distinct().Count().ShouldBe(1);
        results.Count(r => !r.Value.WasReplayed).ShouldBe(1);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(7_500));
        (await _ledger.ScalarAsync("SELECT count(*) FROM ledger.journal_transactions WHERE idempotency_key = $1", key)).ShouldBe(1);
    }

    [Fact]
    public async Task DuplicateReferenceWithDifferentKey_IsRejected()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        string reference = NewKey("ref");
        Money amount = Ngn100(100);

        Task<Result<LedgerTransactionDto>> Post(string key) => _ledger.WithLedgerAsync(l => l.PostTransferAsync(
            new PostTransferRequest(key, reference, "test", [new(bank.Id, EntrySide.Debit, amount), new(merchant.Id, EntrySide.Credit, amount)]), Ct));

        (await Post(NewKey())).IsSuccess.ShouldBeTrue();
        (await Post(NewKey())).Error!.Code.ShouldBe(LedgerErrorCodes.DuplicateReference);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(amount);
    }

    // ---- Concurrent transactions cannot create incorrect balances ----------------------------------------------

    [Fact]
    public async Task ConcurrentDebits_NeverOverdrawTheAccount()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(2_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);

        Result<LedgerTransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 50).Select(_ => Task.Run(() => _ledger.TransferAsync(merchant.Id, payable.Id, 100), Ct)));

        results.Count(r => r.IsSuccess).ShouldBe(20);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == LedgerErrorCodes.InsufficientFunds);

        AccountBalanceDto balance = await _ledger.BalanceAsync(merchant.Id);
        balance.Available.ShouldBe(Ngn100(0));
        balance.Posted.ShouldBe(Ngn100(0));
        (await _ledger.BalanceAsync(payable.Id)).Posted.ShouldBe(Ngn100(2_000));
        (await _ledger.WithReportingAsync(r => r.VerifyIntegrityAsync(Ct))).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public async Task ConcurrentOppositeDirectionTransfers_CompleteWithoutDeadlockAndConserveMoney()
    {
        (_, LedgerAccountDto a) = await _ledger.FundedMerchantAsync(10_000);
        (_, LedgerAccountDto b) = await _ledger.FundedMerchantAsync(10_000);

        Result<LedgerTransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 40).Select(i => Task.Run(
                () => i % 2 == 0 ? _ledger.TransferAsync(a.Id, b.Id, 10 + i) : _ledger.TransferAsync(b.Id, a.Id, 10 + i), Ct)));

        results.ShouldAllBe(r => r.IsSuccess);
        long movedAtoB = Enumerable.Range(0, 40).Where(i => i % 2 == 0).Sum(i => 10L + i);
        long movedBtoA = Enumerable.Range(0, 40).Where(i => i % 2 == 1).Sum(i => 10L + i);

        (await _ledger.BalanceAsync(a.Id)).Posted.ShouldBe(Ngn100(10_000 - movedAtoB + movedBtoA));
        (await _ledger.BalanceAsync(b.Id)).Posted.ShouldBe(Ngn100(10_000 + movedAtoB - movedBtoA));
    }

    [Fact]
    public async Task ConcurrentHoldsAndDebits_NeverExceedAvailableFunds()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(1_000);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);

        Result<LedgerTransactionDto>[] results = await Task.WhenAll(
            Enumerable.Range(0, 30).Select(i => Task.Run(() => i % 2 == 0
                ? _ledger.TransferAsync(merchant.Id, payable.Id, 100)
                : _ledger.WithLedgerAsync(l =>
                {
                    string key = NewKey("hold");
                    return l.CreatePendingTransferAsync(
                        new CreatePendingTransferRequest(key, key, "test.hold", merchant.Id, payable.Id, Ngn100(100), DateTimeOffset.UtcNow.AddHours(1)), Ct);
                }), Ct)));

        results.Count(r => r.IsSuccess).ShouldBe(10);
        AccountBalanceDto balance = await _ledger.BalanceAsync(merchant.Id);
        balance.Available.ShouldBe(Ngn100(0));
        (balance.Posted.MinorUnits - balance.DebitsPending.MinorUnits).ShouldBe(0);
    }

    // ---- Failed transactions leave no partial entries ----------------------------------------------------------

    [Fact]
    public async Task FailedTransfer_LeavesNoEntriesAndNoBalanceChange()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(500);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        AccountBalanceDto bankBefore = await _ledger.BalanceAsync(bank.Id);
        string key = NewKey();

        // Leg 1 alone would succeed; leg 2 overdraws the merchant, so the whole transaction must be rejected.
        Result<LedgerTransactionDto> result = await _ledger.WithLedgerAsync(l => l.PostTransferAsync(
            new PostTransferRequest(key, key, "test",
            [
                new(bank.Id, EntrySide.Debit, Ngn100(100)),
                new(payable.Id, EntrySide.Credit, Ngn100(100)),
                new(merchant.Id, EntrySide.Debit, Ngn100(600)),
                new(payable.Id, EntrySide.Credit, Ngn100(600)),
            ]),
            Ct));

        result.Error!.Code.ShouldBe(LedgerErrorCodes.InsufficientFunds);
        (await _ledger.ScalarAsync("SELECT count(*) FROM ledger.journal_transactions WHERE idempotency_key = $1", key)).ShouldBe(0);
        (await _ledger.ScalarAsync("SELECT count(*) FROM ledger.journal_entries WHERE account_id = $1", payable.Id)).ShouldBe(0);
        (await _ledger.BalanceAsync(bank.Id)).ShouldBe(bankBefore);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(500));
        (await _ledger.BalanceAsync(payable.Id)).Version.ShouldBe(0);
    }

    [Fact]
    public async Task FailedTransfer_CanBeRetriedWithTheSameKeyOnceFixed()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerAccountDto payable = await _ledger.OpenAsync(AccountType.Liability);
        string key = NewKey();

        (await _ledger.TransferAsync(merchant.Id, payable.Id, 300, idempotencyKey: key)).Error!.Code.ShouldBe(LedgerErrorCodes.InsufficientFunds);

        (await _ledger.TransferAsync(bank.Id, merchant.Id, 300)).IsSuccess.ShouldBeTrue();
        LedgerTransactionDto retried = (await _ledger.TransferAsync(merchant.Id, payable.Id, 300, idempotencyKey: key)).Value;
        retried.WasReplayed.ShouldBeFalse();
    }

    [Fact]
    public async Task TransferToMissingAccount_IsRejectedWithoutEffect()
    {
        (_, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(500);

        (await _ledger.TransferAsync(merchant.Id, Guid.CreateVersion7(), 100)).Error!.Code.ShouldBe(LedgerErrorCodes.AccountNotFound);
        (await _ledger.BalanceAsync(merchant.Id)).Posted.ShouldBe(Ngn100(500));
    }

    // ---- Posted entries cannot be silently modified ------------------------------------------------------------

    [Theory]
    [InlineData("UPDATE ledger.journal_entries SET amount = amount + 1 WHERE transaction_id = $1")]
    [InlineData("DELETE FROM ledger.journal_entries WHERE transaction_id = $1")]
    [InlineData("UPDATE ledger.journal_transactions SET description = 'tampered' WHERE id = $1")]
    [InlineData("DELETE FROM ledger.journal_transactions WHERE id = $1")]
    public async Task Database_RejectsModificationOfPostedJournal(string sql)
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerTransactionDto posted = (await _ledger.TransferAsync(bank.Id, merchant.Id, 1_000)).Value;

        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection) { Parameters = { new() { Value = posted.Id } } };

        PostgresException error = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        error.SqlState.ShouldBe(PostgresErrorCodes.RestrictViolation);
        (await _ledger.ScalarAsync("SELECT sum(amount) FROM ledger.journal_entries WHERE transaction_id = $1", posted.Id)).ShouldBe(2_000);
    }

    [Theory]
    [InlineData("TRUNCATE ledger.journal_entries CASCADE")]
    [InlineData("TRUNCATE ledger.journal_transactions CASCADE")]
    public async Task Database_RejectsTruncationOfJournal(string sql)
    {
        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        PostgresException error = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        error.SqlState.ShouldBe(PostgresErrorCodes.RestrictViolation);
    }

    [Fact]
    public async Task Database_RejectsAppendingEntriesToCommittedTransaction()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);
        LedgerTransactionDto posted = (await _ledger.TransferAsync(bank.Id, merchant.Id, 1_000)).Value;

        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Ct);

        // A balanced pair would pass the balance check; the append guard must still refuse it.
        PostgresException error = await Should.ThrowAsync<PostgresException>(
            () => InsertEntryAsync(connection, transaction, posted.Id, bank.Id, "Debit", 50, "NGN"));
        error.SqlState.ShouldBe(PostgresErrorCodes.RestrictViolation);
    }

    // ---- Currency mismatches are rejected ----------------------------------------------------------------------

    [Fact]
    public async Task Transfer_InWrongCurrencyForAccount_IsRejected()
    {
        (LedgerAccountDto bank, LedgerAccountDto merchant) = await _ledger.FundedMerchantAsync(0);

        Result<LedgerTransactionDto> result = await _ledger.TransferAsync(bank.Id, merchant.Id, 100, Usd);

        result.Error!.Code.ShouldBe(LedgerErrorCodes.CurrencyMismatch);
        (await _ledger.BalanceAsync(merchant.Id)).Version.ShouldBe(0);
    }

    [Fact]
    public async Task Database_RejectsEntryWhoseCurrencyDiffersFromAccount()
    {
        (LedgerAccountDto bank, _) = await _ledger.FundedMerchantAsync(0);

        await using NpgsqlConnection connection = await _ledger.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Ct);
        Guid transactionId = await InsertTransactionAsync(connection, transaction);

        PostgresException error = await Should.ThrowAsync<PostgresException>(
            () => InsertEntryAsync(connection, transaction, transactionId, bank.Id, "Debit", 100, "USD"));
        error.SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task MultiCurrencyTransfer_BalancesPerCurrency()
    {
        LedgerAccountDto ngnBank = await _ledger.OpenAsync(AccountType.Asset, Ngn);
        LedgerAccountDto ngnFx = await _ledger.OpenAsync(AccountType.Liability, Ngn);
        LedgerAccountDto usdBank = await _ledger.OpenAsync(AccountType.Asset, Usd);
        LedgerAccountDto usdFx = await _ledger.OpenAsync(AccountType.Liability, Usd);
        string key = NewKey("fx");

        Result<LedgerTransactionDto> result = await _ledger.WithLedgerAsync(l => l.PostTransferAsync(
            new PostTransferRequest(key, key, "fx.conversion",
            [
                new(ngnBank.Id, EntrySide.Debit, Money.FromMinorUnits(160_000_00, Ngn)),
                new(ngnFx.Id, EntrySide.Credit, Money.FromMinorUnits(160_000_00, Ngn)),
                new(usdBank.Id, EntrySide.Debit, Money.FromMinorUnits(100_00, Usd)),
                new(usdFx.Id, EntrySide.Credit, Money.FromMinorUnits(100_00, Usd)),
            ]),
            Ct));

        result.IsSuccess.ShouldBeTrue();
        (await _ledger.WithReportingAsync(r => r.GetTrialBalanceAsync(Ngn, Ct))).IsBalanced.ShouldBeTrue();
        (await _ledger.WithReportingAsync(r => r.GetTrialBalanceAsync(Usd, Ct))).IsBalanced.ShouldBeTrue();
        (await _ledger.BalanceAsync(usdFx.Id)).Posted.ShouldBe(Money.FromMinorUnits(100_00, Usd));
    }

    private static async Task<Guid> InsertTransactionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        Guid id = Guid.CreateVersion7();
        string key = NewKey("raw");
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO ledger.journal_transactions (id, reference, idempotency_key, request_hash, kind, type, posted_at)
            VALUES ($1, $2, $2, repeat('0', 64), 'Posted', 'raw.sql', now())
            """,
            connection,
            transaction)
        {
            Parameters = { new() { Value = id }, new() { Value = key } },
        };
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    private static async Task InsertEntryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid transactionId, Guid accountId, string side, long amount, string currency)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO ledger.journal_entries (id, transaction_id, account_id, side, amount, currency_code)
            VALUES ($1, $2, $3, $4, $5, $6)
            """,
            connection,
            transaction)
        {
            Parameters =
            {
                new() { Value = Guid.CreateVersion7() },
                new() { Value = transactionId },
                new() { Value = accountId },
                new() { Value = side },
                new() { Value = amount },
                new() { Value = currency },
            },
        };
        await command.ExecuteNonQueryAsync(Ct);
    }
}
