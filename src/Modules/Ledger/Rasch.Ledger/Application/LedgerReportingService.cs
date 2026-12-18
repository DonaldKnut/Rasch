using Microsoft.EntityFrameworkCore;
using Rasch.Ledger.Contracts;
using Rasch.Ledger.Persistence;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Application;

internal sealed class LedgerReportingService : ILedgerReporting
{
    public const int MaxStatementPageSize = 500;

    // Recomputes every balance from the immutable journal. Posted totals come from Posted, PostPending and Reversal
    // entries; pending totals come only from holds that are still open.
    private const string BalanceDriftSql = """
        WITH expected AS (
            SELECT e.account_id,
                   COALESCE(SUM(e.amount) FILTER (WHERE e.side = 'Debit'  AND t.kind <> 'Pending'), 0)::bigint AS debits_posted,
                   COALESCE(SUM(e.amount) FILTER (WHERE e.side = 'Credit' AND t.kind <> 'Pending'), 0)::bigint AS credits_posted,
                   COALESCE(SUM(e.amount) FILTER (WHERE e.side = 'Debit'  AND t.kind = 'Pending' AND p.status = 'Open'), 0)::bigint AS debits_pending,
                   COALESCE(SUM(e.amount) FILTER (WHERE e.side = 'Credit' AND t.kind = 'Pending' AND p.status = 'Open'), 0)::bigint AS credits_pending
            FROM ledger.journal_entries e
            JOIN ledger.journal_transactions t ON t.id = e.transaction_id
            LEFT JOIN ledger.pending_transfers p ON p.transaction_id = t.id
            GROUP BY e.account_id
        )
        SELECT b.account_id,
               b.debits_posted AS stored_debits_posted,
               COALESCE(x.debits_posted, 0) AS expected_debits_posted,
               b.credits_posted AS stored_credits_posted,
               COALESCE(x.credits_posted, 0) AS expected_credits_posted,
               b.debits_pending AS stored_debits_pending,
               COALESCE(x.debits_pending, 0) AS expected_debits_pending,
               b.credits_pending AS stored_credits_pending,
               COALESCE(x.credits_pending, 0) AS expected_credits_pending
        FROM ledger.account_balances b
        LEFT JOIN expected x ON x.account_id = b.account_id
        WHERE b.debits_posted <> COALESCE(x.debits_posted, 0)
           OR b.credits_posted <> COALESCE(x.credits_posted, 0)
           OR b.debits_pending <> COALESCE(x.debits_pending, 0)
           OR b.credits_pending <> COALESCE(x.credits_pending, 0)
        ORDER BY b.account_id
        """;

    private const string UnbalancedTransactionsSql = """
        SELECT s.transaction_id AS "Value"
        FROM (
            SELECT transaction_id
            FROM ledger.journal_entries
            GROUP BY transaction_id, currency_code
            HAVING SUM(CASE WHEN side = 'Debit' THEN amount ELSE -amount END) <> 0
        ) s
        UNION
        SELECT t.id AS "Value"
        FROM ledger.journal_transactions t
        WHERE (SELECT COUNT(*) FROM ledger.journal_entries e WHERE e.transaction_id = t.id) < 2
        """;

    private readonly LedgerDbContext _db;
    private readonly TimeProvider _timeProvider;

    public LedgerReportingService(LedgerDbContext db, TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    public async Task<Result<AccountStatementDto>> GetStatementAsync(Guid accountId, int limit, long? afterSequence, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaxStatementPageSize)
        {
            return Result.Failure<AccountStatementDto>(LedgerErrors.InvalidRequest($"Limit must be between 1 and {MaxStatementPageSize}."));
        }

        if (!await _db.Accounts.AnyAsync(a => a.Id == accountId, cancellationToken))
        {
            return Result.Failure<AccountStatementDto>(LedgerErrors.AccountNotFound(accountId));
        }

        var rows = await (
            from entry in _db.JournalEntries.AsNoTracking()
            join transaction in _db.JournalTransactions.AsNoTracking() on entry.TransactionId equals transaction.Id
            where entry.AccountId == accountId && (afterSequence == null || entry.Sequence > afterSequence)
            orderby entry.Sequence
            select new
            {
                entry.Sequence,
                EntryId = entry.Id,
                entry.TransactionId,
                transaction.Reference,
                transaction.Kind,
                transaction.Type,
                entry.Side,
                entry.Amount,
                entry.CurrencyCode,
                transaction.PostedAt,
            })
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        bool hasMore = rows.Count > limit;
        var lines = rows
            .Take(limit)
            .Select(r => new StatementLineDto(
                r.Sequence,
                r.EntryId,
                r.TransactionId,
                r.Reference,
                r.Kind,
                r.Type,
                r.Side,
                Money.FromMinorUnits(r.Amount, Currency.FromCode(r.CurrencyCode)),
                r.PostedAt))
            .ToList();

        return Result.Success(new AccountStatementDto(accountId, lines, hasMore ? lines[^1].Sequence : null));
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(Currency currency, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);

        var rows = await (
            from account in _db.Accounts.AsNoTracking()
            join balance in _db.AccountBalances.AsNoTracking() on account.Id equals balance.AccountId
            where account.CurrencyCode == currency.Code
            orderby account.Code
            select new { account.Id, account.Code, account.Type, balance.DebitsPosted, balance.CreditsPosted })
            .ToListAsync(cancellationToken);

        long totalDebits = 0;
        long totalCredits = 0;
        var lines = new List<TrialBalanceLineDto>(rows.Count);
        foreach (var row in rows)
        {
            totalDebits = checked(totalDebits + row.DebitsPosted);
            totalCredits = checked(totalCredits + row.CreditsPosted);
            lines.Add(new TrialBalanceLineDto(
                row.Id,
                row.Code,
                row.Type,
                Money.FromMinorUnits(row.DebitsPosted, currency),
                Money.FromMinorUnits(row.CreditsPosted, currency)));
        }

        return new TrialBalanceDto(
            currency,
            lines,
            Money.FromMinorUnits(totalDebits, currency),
            Money.FromMinorUnits(totalCredits, currency));
    }

    public async Task<LedgerIntegrityReportDto> VerifyIntegrityAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset checkedAt = _timeProvider.GetUtcNow();

        List<BalanceDriftRow> drifts = await _db.Database.SqlQueryRaw<BalanceDriftRow>(BalanceDriftSql).ToListAsync(cancellationToken);
        List<Guid> unbalanced = await _db.Database.SqlQueryRaw<Guid>(UnbalancedTransactionsSql).ToListAsync(cancellationToken);

        return new LedgerIntegrityReportDto(
            checkedAt,
            drifts.Select(d => new BalanceDriftDto(
                d.AccountId,
                d.StoredDebitsPosted,
                d.ExpectedDebitsPosted,
                d.StoredCreditsPosted,
                d.ExpectedCreditsPosted,
                d.StoredDebitsPending,
                d.ExpectedDebitsPending,
                d.StoredCreditsPending,
                d.ExpectedCreditsPending)).ToList(),
            unbalanced);
    }

    private sealed class BalanceDriftRow
    {
        public Guid AccountId { get; init; }

        public long StoredDebitsPosted { get; init; }

        public long ExpectedDebitsPosted { get; init; }

        public long StoredCreditsPosted { get; init; }

        public long ExpectedCreditsPosted { get; init; }

        public long StoredDebitsPending { get; init; }

        public long ExpectedDebitsPending { get; init; }

        public long StoredCreditsPending { get; init; }

        public long ExpectedCreditsPending { get; init; }
    }
}
