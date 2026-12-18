using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;
using Rasch.Ledger.Contracts;
using Rasch.Ledger.Domain;
using Rasch.Ledger.Persistence;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Application;

/// <summary>
/// Executes ledger commands. Each money-moving command: (1) replays if its idempotency key was already committed,
/// (2) locks the affected balance rows in ascending account-id order, (3) validates against the locked state,
/// (4) writes the immutable journal and updated balances in one database transaction.
/// Lock order is always pending-transfer row first, then balance rows, which prevents deadlocks between commands.
/// </summary>
internal sealed partial class LedgerService : ILedger
{
    private readonly LedgerDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LedgerService> _logger;

    public LedgerService(LedgerDbContext db, TimeProvider timeProvider, ILogger<LedgerService> logger)
    {
        _db = db;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<LedgerAccountDto>> OpenAccountAsync(OpenAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Result<LedgerAccount> opened = LedgerAccount.Open(Guid.CreateVersion7(now), request, now);
        if (opened.IsFailure)
        {
            return Result.Failure<LedgerAccountDto>(opened.Error!);
        }

        _db.ChangeTracker.Clear();
        _db.Accounts.Add(opened.Value);
        _db.AccountBalances.Add(AccountBalance.OpenFor(opened.Value, now));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, LedgerConstraintNames.AccountCodeUnique))
        {
            _db.ChangeTracker.Clear();
            return Result.Failure<LedgerAccountDto>(LedgerErrors.AccountCodeTaken(request.Code));
        }

        return Result.Success(opened.Value.ToDto());
    }

    public Task<Result<LedgerTransactionDto>> PostTransferAsync(PostTransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result valid = FirstFailure(
            TransferRules.ValidateCommand(request),
            TransferRules.ValidateDescriptors(request.Type, request.Description, request.Metadata),
            TransferRules.ValidateEntries(request.Entries));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<LedgerTransactionDto>(valid.Error!));
        }

        string requestHash = RequestHasher.ForPostTransfer(request);

        return ExecuteIdempotentAsync(request, requestHash, async (now, ct) =>
        {
            (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync(request.Entries.Select(e => e.AccountId), ct);
            if (lockError is not null)
            {
                return WorkOutcome.Fail(lockError);
            }

            foreach (EntryRequest entry in request.Entries)
            {
                if (locked!.CheckCanPost(entry.AccountId, entry.Amount.Currency.Code) is { } error)
                {
                    return WorkOutcome.Fail(error);
                }
            }

            locked!.CaptureAvailableBalances();
            foreach (EntryRequest entry in request.Entries)
            {
                locked.Balance(entry.AccountId).ApplyPosted(entry.Side, entry.Amount.MinorUnits, now);
            }

            if (locked.FindOverdraft() is { } overdraft)
            {
                return WorkOutcome.Fail(overdraft);
            }

            JournalTransaction transaction = JournalTransaction.Record(
                LedgerTransactionKind.Posted,
                request,
                requestHash,
                request.Type,
                request.Description,
                RequestHasher.SerializeMetadata(request.Metadata),
                request.Entries.Select(e => (e.AccountId, e.Side, e.Amount.MinorUnits, e.Amount.Currency.Code)),
                now);

            _db.JournalTransactions.Add(transaction);
            return WorkOutcome.Ok(transaction);
        }, cancellationToken);
    }

    public Task<Result<LedgerTransactionDto>> CreatePendingTransferAsync(CreatePendingTransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result valid = FirstFailure(
            TransferRules.ValidateCommand(request),
            TransferRules.ValidateDescriptors(request.Type, request.Description, request.Metadata),
            TransferRules.ValidateHold(request.DebitAccountId, request.CreditAccountId, request.Amount, request.ExpiresAt, _timeProvider.GetUtcNow()));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<LedgerTransactionDto>(valid.Error!));
        }

        string requestHash = RequestHasher.ForCreatePending(request);
        long amount = request.Amount.MinorUnits;
        string currency = request.Amount.Currency.Code;

        return ExecuteIdempotentAsync(request, requestHash, async (now, ct) =>
        {
            (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync([request.DebitAccountId, request.CreditAccountId], ct);
            if (lockError is not null)
            {
                return WorkOutcome.Fail(lockError);
            }

            if ((locked!.CheckCanPost(request.DebitAccountId, currency) ?? locked.CheckCanPost(request.CreditAccountId, currency)) is { } error)
            {
                return WorkOutcome.Fail(error);
            }

            locked.CaptureAvailableBalances();
            locked.Balance(request.DebitAccountId).ApplyPending(EntrySide.Debit, amount, now);
            locked.Balance(request.CreditAccountId).ApplyPending(EntrySide.Credit, amount, now);

            if (locked.FindOverdraft() is { } overdraft)
            {
                return WorkOutcome.Fail(overdraft);
            }

            JournalTransaction transaction = JournalTransaction.Record(
                LedgerTransactionKind.Pending,
                request,
                requestHash,
                request.Type,
                request.Description,
                RequestHasher.SerializeMetadata(request.Metadata),
                [(request.DebitAccountId, EntrySide.Debit, amount, currency), (request.CreditAccountId, EntrySide.Credit, amount, currency)],
                now);

            _db.JournalTransactions.Add(transaction);
            _db.PendingTransfers.Add(PendingTransfer.Open(
                transaction.Id, request.DebitAccountId, request.CreditAccountId, amount, currency, request.ExpiresAt));
            return WorkOutcome.Ok(transaction);
        }, cancellationToken);
    }

    public Task<Result<LedgerTransactionDto>> PostPendingTransferAsync(PostPendingTransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result valid = FirstFailure(
            TransferRules.ValidateCommand(request),
            request.Description?.Length > JournalTransaction.MaxDescriptionLength
                ? Result.Failure(LedgerErrors.InvalidRequest("Description must be at most 500 characters."))
                : Result.Success(),
            request.Amount is { IsPositive: false }
                ? Result.Failure(LedgerErrors.InvalidRequest("Amount to post must be positive."))
                : Result.Success());
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<LedgerTransactionDto>(valid.Error!));
        }

        string requestHash = RequestHasher.ForPostPending(request);

        return ExecuteIdempotentAsync(request, requestHash, async (now, ct) =>
        {
            PendingTransfer? pending = await LockPendingTransferAsync(request.PendingTransactionId, ct);
            if (pending is null)
            {
                return WorkOutcome.Fail(LedgerErrors.PendingNotFound(request.PendingTransactionId));
            }

            if (pending.Status != PendingTransferStatus.Open)
            {
                return WorkOutcome.Fail(pending.Status == PendingTransferStatus.Expired
                    ? LedgerErrors.PendingExpired(pending.Id)
                    : LedgerErrors.PendingAlreadyResolved(pending.Id, pending.Status));
            }

            (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync([pending.DebitAccountId, pending.CreditAccountId], ct);
            if (lockError is not null)
            {
                return WorkOutcome.Fail(lockError);
            }

            if (pending.IsExpiredAt(now))
            {
                ReleaseHold(pending, locked!, now);
                pending.MarkExpired(now);
                return WorkOutcome.Fail(LedgerErrors.PendingExpired(pending.Id), commitDespiteError: true);
            }

            if (request.Amount is not null && !string.Equals(request.Amount.Currency.Code, pending.CurrencyCode, StringComparison.Ordinal))
            {
                return WorkOutcome.Fail(LedgerErrors.CurrencyMismatch(pending.DebitAccountId, pending.CurrencyCode, request.Amount.Currency.Code));
            }

            long postAmount = request.Amount?.MinorUnits ?? pending.Amount;
            if (postAmount > pending.Amount)
            {
                return WorkOutcome.Fail(LedgerErrors.AmountExceedsPending(pending.Id));
            }

            if ((locked!.CheckCanPost(pending.DebitAccountId, pending.CurrencyCode) ?? locked.CheckCanPost(pending.CreditAccountId, pending.CurrencyCode)) is { } error)
            {
                return WorkOutcome.Fail(error);
            }

            string type = await _db.JournalTransactions.Where(t => t.Id == pending.Id).Select(t => t.Type).SingleAsync(ct);

            locked.CaptureAvailableBalances();
            ReleaseHold(pending, locked, now);
            locked.Balance(pending.DebitAccountId).ApplyPosted(EntrySide.Debit, postAmount, now);
            locked.Balance(pending.CreditAccountId).ApplyPosted(EntrySide.Credit, postAmount, now);

            if (locked.FindOverdraft() is { } overdraft)
            {
                return WorkOutcome.Fail(overdraft);
            }

            JournalTransaction transaction = JournalTransaction.Record(
                LedgerTransactionKind.PostPending,
                request,
                requestHash,
                type,
                request.Description,
                metadata: null,
                [(pending.DebitAccountId, EntrySide.Debit, postAmount, pending.CurrencyCode), (pending.CreditAccountId, EntrySide.Credit, postAmount, pending.CurrencyCode)],
                now,
                pendingTransactionId: pending.Id);

            _db.JournalTransactions.Add(transaction);
            pending.MarkPosted(transaction.Id, postAmount, now);
            return WorkOutcome.Ok(transaction);
        }, cancellationToken);
    }

    public async Task<Result<PendingTransferDto>> VoidPendingTransferAsync(VoidPendingTransferRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > PendingTransfer.MaxReasonLength)
        {
            return Result.Failure<PendingTransferDto>(LedgerErrors.InvalidRequest("A void reason of at most 500 characters is required."));
        }

        _db.ChangeTracker.Clear();
        await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        PendingTransfer? pending = await LockPendingTransferAsync(request.PendingTransactionId, cancellationToken);
        if (pending is null)
        {
            return Result.Failure<PendingTransferDto>(LedgerErrors.PendingNotFound(request.PendingTransactionId));
        }

        if (pending.Status == PendingTransferStatus.Voided)
        {
            return Result.Success(pending.ToDto());
        }

        if (pending.Status != PendingTransferStatus.Open)
        {
            return Result.Failure<PendingTransferDto>(LedgerErrors.PendingAlreadyResolved(pending.Id, pending.Status));
        }

        (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync([pending.DebitAccountId, pending.CreditAccountId], cancellationToken);
        if (lockError is not null)
        {
            return Result.Failure<PendingTransferDto>(lockError);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        ReleaseHold(pending, locked!, now);
        pending.MarkVoided(request.Reason, now);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(pending.ToDto());
    }

    public Task<Result<LedgerTransactionDto>> ReverseTransactionAsync(ReverseTransactionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result valid = FirstFailure(
            TransferRules.ValidateCommand(request),
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > JournalTransaction.MaxDescriptionLength
                ? Result.Failure(LedgerErrors.InvalidRequest("A reversal reason of at most 500 characters is required."))
                : Result.Success());
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<LedgerTransactionDto>(valid.Error!));
        }

        string requestHash = RequestHasher.ForReversal(request);

        return ExecuteIdempotentAsync(request, requestHash, async (now, ct) =>
        {
            JournalTransaction? original = await _db.JournalTransactions
                .AsNoTracking()
                .Include(t => t.Entries)
                .SingleOrDefaultAsync(t => t.Id == request.TransactionId, ct);

            if (original is null)
            {
                return WorkOutcome.Fail(LedgerErrors.TransactionNotFound(request.TransactionId));
            }

            if (original.Kind is not (LedgerTransactionKind.Posted or LedgerTransactionKind.PostPending))
            {
                return WorkOutcome.Fail(LedgerErrors.NotReversible(original.Id, original.Kind));
            }

            (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync(original.Entries.Select(e => e.AccountId), ct);
            if (lockError is not null)
            {
                return WorkOutcome.Fail(lockError);
            }

            // Checked only after the locks: a concurrent reversal commits while holding them, so this read sees it.
            if (await _db.JournalTransactions.AnyAsync(t => t.ReversesTransactionId == original.Id, ct))
            {
                return WorkOutcome.Fail(LedgerErrors.AlreadyReversed(original.Id));
            }

            foreach (JournalEntry entry in original.Entries)
            {
                if (locked!.CheckCanPost(entry.AccountId, entry.CurrencyCode, isCorrection: true) is { } error)
                {
                    return WorkOutcome.Fail(error);
                }
            }

            var mirrored = original.Entries
                .OrderBy(e => e.Sequence)
                .Select(e => (e.AccountId, Side: e.Side == EntrySide.Debit ? EntrySide.Credit : EntrySide.Debit, e.Amount, e.CurrencyCode))
                .ToList();

            locked!.CaptureAvailableBalances();
            foreach ((Guid accountId, EntrySide side, long amount, _) in mirrored)
            {
                locked.Balance(accountId).ApplyPosted(side, amount, now);
            }

            if (locked.FindOverdraft() is { } overdraft)
            {
                return WorkOutcome.Fail(overdraft);
            }

            JournalTransaction reversal = JournalTransaction.Record(
                LedgerTransactionKind.Reversal,
                request,
                requestHash,
                original.Type,
                request.Reason,
                metadata: null,
                mirrored,
                now,
                reversesTransactionId: original.Id);

            _db.JournalTransactions.Add(reversal);
            return WorkOutcome.Ok(reversal);
        }, cancellationToken);
    }

    public Task<Result<LedgerAccountDto>> FreezeAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken) =>
        ChangeAccountStatusAsync(accountId, (account, _, now) => account.Freeze(reason, now), cancellationToken);

    public Task<Result<LedgerAccountDto>> UnfreezeAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken) =>
        ChangeAccountStatusAsync(accountId, (account, _, now) => account.Unfreeze(reason, now), cancellationToken);

    public Task<Result<LedgerAccountDto>> CloseAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken) =>
        ChangeAccountStatusAsync(accountId, (account, balance, now) => account.Close(balance, reason, now), cancellationToken);

    public async Task<Result<LedgerAccountDto>> GetAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        LedgerAccount? account = await _db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);
        return account is null
            ? Result.Failure<LedgerAccountDto>(LedgerErrors.AccountNotFound(accountId))
            : Result.Success(account.ToDto());
    }

    public async Task<Result<LedgerAccountDto>> GetAccountByCodeAsync(string code, CancellationToken cancellationToken)
    {
        LedgerAccount? account = await _db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Code == code, cancellationToken);
        return account is null
            ? Result.Failure<LedgerAccountDto>(LedgerErrors.AccountNotFound(code))
            : Result.Success(account.ToDto());
    }

    public async Task<Result<AccountBalanceDto>> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var row = await (
            from account in _db.Accounts.AsNoTracking()
            join balance in _db.AccountBalances.AsNoTracking() on account.Id equals balance.AccountId
            where account.Id == accountId
            select new { account.NormalSide, Balance = balance })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? Result.Failure<AccountBalanceDto>(LedgerErrors.AccountNotFound(accountId))
            : Result.Success(row.Balance.ToDto(row.NormalSide));
    }

    public async Task<Result<LedgerTransactionDto>> GetTransactionAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        JournalTransaction? transaction = await _db.JournalTransactions
            .AsNoTracking()
            .Include(t => t.Entries)
            .SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);

        return transaction is null
            ? Result.Failure<LedgerTransactionDto>(LedgerErrors.TransactionNotFound(transactionId))
            : Result.Success(transaction.ToDto(wasReplayed: false));
    }

    public async Task<Result<PendingTransferDto>> GetPendingTransferAsync(Guid pendingTransactionId, CancellationToken cancellationToken)
    {
        PendingTransfer? pending = await _db.PendingTransfers.AsNoTracking().SingleOrDefaultAsync(p => p.Id == pendingTransactionId, cancellationToken);
        return pending is null
            ? Result.Failure<PendingTransferDto>(LedgerErrors.PendingNotFound(pendingTransactionId))
            : Result.Success(pending.ToDto());
    }

    /// <summary>Releases holds whose expiry has passed. Rows locked by concurrent commands are skipped and picked up next run.</summary>
    internal async Task<int> ExpireDuePendingTransfersAsync(int batchSize, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        List<PendingTransfer> due = await _db.PendingTransfers
            .FromSql($"SELECT * FROM ledger.pending_transfers WHERE status = 'Open' AND expires_at <= {now} ORDER BY expires_at LIMIT {batchSize} FOR UPDATE SKIP LOCKED")
            .ToListAsync(cancellationToken);

        if (due.Count == 0)
        {
            return 0;
        }

        (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync(
            due.SelectMany(p => new[] { p.DebitAccountId, p.CreditAccountId }), cancellationToken);
        if (lockError is not null)
        {
            throw new InvalidOperationException($"Pending transfers reference a missing account: {lockError.Message}");
        }

        foreach (PendingTransfer pending in due)
        {
            ReleaseHold(pending, locked!, now);
            pending.MarkExpired(now);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogHoldsExpired(due.Count);
        return due.Count;
    }

    private async Task<Result<LedgerTransactionDto>> ExecuteIdempotentAsync(
        ILedgerCommand command,
        string requestHash,
        Func<DateTimeOffset, CancellationToken, Task<WorkOutcome>> work,
        CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            _db.ChangeTracker.Clear();

            JournalTransaction? existing = await _db.JournalTransactions
                .AsNoTracking()
                .Include(t => t.Entries)
                .SingleOrDefaultAsync(t => t.IdempotencyKey == command.IdempotencyKey, cancellationToken);

            if (existing is not null)
            {
                return string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal)
                    ? Result.Success(existing.ToDto(wasReplayed: true))
                    : Result.Failure<LedgerTransactionDto>(LedgerErrors.IdempotencyKeyReused(command.IdempotencyKey));
            }

            await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            WorkOutcome outcome = await work(_timeProvider.GetUtcNow(), cancellationToken);

            try
            {
                if (outcome.Error is not null)
                {
                    if (outcome.CommitDespiteError)
                    {
                        await _db.SaveChangesAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                    }
                    else
                    {
                        await transaction.RollbackAsync(cancellationToken);
                    }

                    _db.ChangeTracker.Clear();
                    return Result.Failure<LedgerTransactionDto>(outcome.Error);
                }

                await _db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (attempt == 0 && IsUniqueViolation(ex, LedgerConstraintNames.IdempotencyKeyUnique))
            {
                // A concurrent request with the same key committed first; loop to replay its result.
                await transaction.RollbackAsync(CancellationToken.None);
                continue;
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex, LedgerConstraintNames.ReferenceUnique))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                _db.ChangeTracker.Clear();
                return Result.Failure<LedgerTransactionDto>(LedgerErrors.DuplicateReference(command.Reference));
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex, LedgerConstraintNames.ReversalUnique))
            {
                await transaction.RollbackAsync(CancellationToken.None);
                _db.ChangeTracker.Clear();
                return Result.Failure<LedgerTransactionDto>(LedgerErrors.AlreadyReversed(outcome.Transaction!.ReversesTransactionId!.Value));
            }

            JournalTransaction recorded = outcome.Transaction!;
            LogTransactionRecorded(recorded.Id, recorded.Kind, recorded.Type);
            return Result.Success(recorded.ToDto(wasReplayed: false));
        }
    }

    private async Task<Result<LedgerAccountDto>> ChangeAccountStatusAsync(
        Guid accountId,
        Func<LedgerAccount, AccountBalance, DateTimeOffset, Result> change,
        CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        (LockedAccounts? locked, Error? lockError) = await LockAccountsAsync([accountId], cancellationToken);
        if (lockError is not null)
        {
            return Result.Failure<LedgerAccountDto>(lockError);
        }

        LedgerAccount account = locked!.Account(accountId);
        Result changed = change(account, locked.Balance(accountId), _timeProvider.GetUtcNow());
        if (changed.IsFailure)
        {
            return Result.Failure<LedgerAccountDto>(changed.Error!);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(account.ToDto());
    }

    private async Task<(LockedAccounts? Locked, Error? Error)> LockAccountsAsync(IEnumerable<Guid> accountIds, CancellationToken cancellationToken)
    {
        Guid[] ids = accountIds.Distinct().ToArray();

        List<AccountBalance> balances = await _db.AccountBalances
            .FromSql($"SELECT * FROM ledger.account_balances WHERE account_id = ANY({ids}) ORDER BY account_id FOR UPDATE")
            .ToListAsync(cancellationToken);

        if (balances.Count != ids.Length)
        {
            Guid missing = ids.Except(balances.Select(b => b.AccountId)).First();
            return (null, LedgerErrors.AccountNotFound(missing));
        }

        List<LedgerAccount> accounts = await _db.Accounts.Where(a => ids.Contains(a.Id)).ToListAsync(cancellationToken);
        return (new LockedAccounts(accounts, balances), null);
    }

    private Task<PendingTransfer?> LockPendingTransferAsync(Guid pendingTransactionId, CancellationToken cancellationToken) =>
        _db.PendingTransfers
            .FromSql($"SELECT * FROM ledger.pending_transfers WHERE transaction_id = {pendingTransactionId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    private static void ReleaseHold(PendingTransfer pending, LockedAccounts locked, DateTimeOffset now)
    {
        locked.Balance(pending.DebitAccountId).ReleasePending(EntrySide.Debit, pending.Amount, now);
        locked.Balance(pending.CreditAccountId).ReleasePending(EntrySide.Credit, pending.Amount, now);
    }

    private static Result FirstFailure(params Result[] results) =>
        results.FirstOrDefault(r => r.IsFailure) ?? Result.Success();

    private static bool IsUniqueViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && string.Equals(postgres.ConstraintName, constraintName, StringComparison.Ordinal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ledger transaction {TransactionId} recorded ({Kind}, {Type})")]
    private partial void LogTransactionRecorded(Guid transactionId, LedgerTransactionKind kind, string type);

    [LoggerMessage(Level = LogLevel.Information, Message = "Released {Count} expired ledger holds")]
    private partial void LogHoldsExpired(int count);

    private sealed record WorkOutcome(JournalTransaction? Transaction, Error? Error, bool CommitDespiteError)
    {
        public static WorkOutcome Ok(JournalTransaction transaction) => new(transaction, null, false);

        public static WorkOutcome Fail(Error error, bool commitDespiteError = false) => new(null, error, commitDespiteError);
    }
}
