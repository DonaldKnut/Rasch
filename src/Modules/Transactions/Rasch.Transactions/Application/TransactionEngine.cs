using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Rasch.Transactions.Persistence;
using Rasch.Transactions.Providers;

namespace Rasch.Transactions.Application;

/// <summary>
/// Drives transactions through their lifecycle. Each step reloads the transaction, performs one idempotent action and
/// persists the result before the next, so a crash at any point leaves a state the engine can resume from:
/// <list type="bullet">
/// <item>A provider attempt is committed as Pending before the provider is called and is never resubmitted; an
/// interrupted or ambiguous call is resolved by inquiry only.</item>
/// <item>Timeouts and errors mean Unknown, never Failed. Funds stay reserved until a definitive outcome.</item>
/// <item>Concurrent processors are serialised by the row version: the loser of a race abandons its step.</item>
/// </list>
/// </summary>
internal sealed partial class TransactionEngine
{
    private const int MaxStepsPerResume = 6;

    private readonly TransactionsDbContext _db;
    private readonly TransactionLedger _ledger;
    private readonly PayoutProviderRegistry _providers;
    private readonly TimeProvider _timeProvider;
    private readonly TransactionsOptions _options;
    private readonly IRequestContext _request;
    private readonly ILogger<TransactionEngine> _logger;

    public TransactionEngine(
        TransactionsDbContext db,
        TransactionLedger ledger,
        PayoutProviderRegistry providers,
        TimeProvider timeProvider,
        IOptions<TransactionsOptions> options,
        IRequestContext request,
        ILogger<TransactionEngine> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _db = db;
        _ledger = ledger;
        _providers = providers;
        _timeProvider = timeProvider;
        _options = options.Value;
        _request = request;
        _logger = logger;
    }

    /// <summary>Claims due transactions (leasing them so other workers skip them) and advances each one.</summary>
    /// <returns>The number of transactions claimed.</returns>
    public async Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> claimed = await ClaimDueAsync(batchSize, cancellationToken);
        foreach (Guid id in claimed)
        {
            try
            {
                await ResumeAsync(id, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The lease expires and the transaction is retried; one bad transaction must not stall the batch.
                LogStepFailed(ex, id);
            }
        }

        return claimed.Count;
    }

    /// <summary>Advances one transaction as far as it can go right now. Safe to call at any time, from any process.</summary>
    public Task<TransactionStatus?> ResumeAsync(Guid transactionId, CancellationToken cancellationToken) =>
        ResumeAsync(transactionId, MaxStepsPerResume, cancellationToken);

    /// <param name="maxSteps">Limits how far to go, e.g. 1 to only reserve funds for a new payout.</param>
    public async Task<TransactionStatus?> ResumeAsync(Guid transactionId, int maxSteps, CancellationToken cancellationToken)
    {
        TransactionStatus? status = null;
        for (int step = 0; step < maxSteps; step++)
        {
            Transaction? transaction = await LoadAsync(transactionId, cancellationToken);
            if (transaction is null)
            {
                return null;
            }

            status = transaction.Status;
            bool continueNow;
            try
            {
                continueNow = await StepAsync(transaction, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another processor (or a provider report) advanced it first; its result stands.
                LogConcurrentStep(transactionId);
                continueNow = false;
            }

            if (!continueNow)
            {
                break;
            }
        }

        return await _db.Transactions.AsNoTracking().Where(t => t.Id == transactionId).Select(t => (TransactionStatus?)t.Status)
            .SingleOrDefaultAsync(cancellationToken) ?? status;
    }

    /// <summary>Applies an outcome reported by a provider (webhook or callback) to the matching attempt.</summary>
    public async Task<Result<Guid>> ApplyProviderReportAsync(ProviderReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);

        for (int retry = 0; ; retry++)
        {
            _db.ChangeTracker.Clear();
            Guid? transactionId = await _db.ProviderAttempts.AsNoTracking()
                .Where(a => a.Provider == report.Provider && a.RequestReference == report.RequestReference)
                .Select(a => (Guid?)a.TransactionId)
                .SingleOrDefaultAsync(cancellationToken);
            if (transactionId is null)
            {
                return Result.Failure<Guid>(TransactionErrors.AttemptNotFound(report.RequestReference));
            }

            Transaction transaction = (await LoadAsync(transactionId.Value, cancellationToken))!;
            ProviderAttempt attempt = transaction.Attempts.Single(a => a.RequestReference == report.RequestReference);
            try
            {
                bool resolved = await ApplyAttemptResultAsync(
                    transaction,
                    attempt,
                    new ProviderResult(report.Outcome, report.ProviderReference, report.ErrorCode, report.Message),
                    TransitionSources.ProviderReport,
                    cancellationToken);
                if (resolved)
                {
                    await ResumeAsync(transaction.Id, cancellationToken);
                }

                return Result.Success(transaction.Id);
            }
            catch (DbUpdateConcurrencyException) when (retry < 3)
            {
                LogConcurrentStep(transaction.Id);
            }
        }
    }

    private async Task<bool> StepAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        if (transaction.Kind == TransactionKind.Collection)
        {
            return transaction.Status switch
            {
                TransactionStatus.Created => await BeginCollectionAsync(transaction, cancellationToken),
                TransactionStatus.Processing => await PostCollectionAsync(transaction, cancellationToken),
                _ => await ClearScheduleAsync(transaction, cancellationToken),
            };
        }

        ProviderAttempt? attempt = transaction.CurrentAttempt;
        return transaction.Status switch
        {
            TransactionStatus.Created => await ReserveAsync(transaction, cancellationToken),
            TransactionStatus.Submitted => await SubmitAsync(transaction, cancellationToken),
            TransactionStatus.Processing or TransactionStatus.Unknown when attempt is null =>
                throw new InvalidOperationException($"Payout {transaction.Id} is {transaction.Status} without a provider attempt."),
            TransactionStatus.Processing or TransactionStatus.Unknown when attempt!.IsResolved => await FinalizeAsync(transaction, attempt, cancellationToken),
            TransactionStatus.Processing or TransactionStatus.Unknown => await InquireAsync(transaction, attempt!, cancellationToken),
            _ => await ClearScheduleAsync(transaction, cancellationToken),
        };
    }

    private async Task<bool> ReserveAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        Result<LedgerTransactionDto> hold = await _ledger.ReservePayoutAsync(transaction, now + _options.HoldLifetime, cancellationToken);
        now = _timeProvider.GetUtcNow();

        if (hold.IsSuccess)
        {
            transaction.MarkReserved(hold.Value.Id, now);
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }

        switch (hold.Error!.Code)
        {
            case LedgerErrorCodes.InsufficientFunds:
                transaction.Fail(TransactionFailureCodes.InsufficientFunds, "The available balance does not cover the amount plus fees.", TransitionSources.Engine, now);
                break;
            case LedgerErrorCodes.AccountNotActive:
                transaction.Fail(TransactionFailureCodes.AccountUnavailable, "The balance is frozen or closed.", TransitionSources.Engine, now);
                break;
            default:
                LogLedgerStepFailed(transaction.Id, "reserve", hold.Error.Code);
                FlagAttention(transaction, $"reserve_failed:{hold.Error.Code}", now);
                transaction.ScheduleNextAction(now + _options.RecoveryDelay, now);
                break;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return false;
    }

    private async Task<bool> SubmitAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IPayoutProvider? provider = _providers.Find(transaction.Provider);
        if (provider is null)
        {
            // Nothing was sent, so releasing the funds is safe.
            Result released = await _ledger.ReleasePayoutAsync(transaction, "No provider available", cancellationToken);
            if (released.IsFailure)
            {
                return await RetryLaterAsync(transaction, "release", released.Error!.Code, cancellationToken);
            }

            transaction.Fail(TransactionErrorCodes.NoProviderAvailable, $"Provider '{transaction.Provider}' is not available.", TransitionSources.Engine, now);
            await _db.SaveChangesAsync(cancellationToken);
            return false;
        }

        // Committed before the call: if we crash mid-call, recovery sees a Pending attempt and inquires instead of resending.
        ProviderAttempt attempt = transaction.StartAttempt(provider.Name, now, now + _options.ProviderCallTimeout + _options.RecoveryDelay);
        await _db.SaveChangesAsync(cancellationToken);

        ProviderResult result = await CallProviderAsync(transaction.Id, ct => provider.SubmitPayoutAsync(Instruction(transaction, attempt), ct), cancellationToken);
        return await ApplyAttemptResultAsync(transaction, attempt, result, TransitionSources.Engine, cancellationToken);
    }

    private async Task<bool> InquireAsync(Transaction transaction, ProviderAttempt attempt, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IPayoutProvider? provider = _providers.Find(attempt.Provider);
        if (provider is null)
        {
            FlagAttention(transaction, "provider_unavailable_for_inquiry", now);
            transaction.ScheduleNextAction(now + _options.MaxInquiryDelay, now);
            await _db.SaveChangesAsync(cancellationToken);
            return false;
        }

        attempt.RecordInquiry(now);
        ProviderResult result = await CallProviderAsync(transaction.Id, ct => provider.InquireAsync(Instruction(transaction, attempt), ct), cancellationToken);
        return await ApplyAttemptResultAsync(transaction, attempt, result, TransitionSources.Engine, cancellationToken);
    }

    /// <returns><c>true</c> if the attempt now has a definitive outcome that still needs to be finalized.</returns>
    private async Task<bool> ApplyAttemptResultAsync(
        Transaction transaction,
        ProviderAttempt attempt,
        ProviderResult result,
        string source,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!attempt.Apply(result.Outcome, result.ProviderReference, result.ErrorCode, result.Message, now))
        {
            LogConflictingOutcome(transaction.Id, attempt.Status, result.Outcome);
            FlagAttention(transaction, $"conflicting_provider_outcome:{result.Outcome}", now);
            await _db.SaveChangesAsync(cancellationToken);
            return false;
        }

        if (attempt.IsResolved)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return !TransactionLifecycle.IsOutcomeFinal(transaction.Status);
        }

        if (attempt.Status == ProviderAttemptStatus.Unknown)
        {
            transaction.MarkOutcomeUnknown(source, now);
        }

        transaction.ScheduleNextAction(now + InquiryDelay(attempt.InquiryCount), now);
        if (attempt.InquiryCount >= _options.InquiriesBeforeAttention)
        {
            FlagAttention(transaction, "provider_outcome_unresolved", now);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return false;
    }

    private async Task<bool> FinalizeAsync(Transaction transaction, ProviderAttempt attempt, CancellationToken cancellationToken)
    {
        if (attempt.Status == ProviderAttemptStatus.Succeeded)
        {
            Result<LedgerTransactionDto> completed = await _ledger.CompletePayoutAsync(transaction, cancellationToken);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (completed.IsSuccess)
            {
                transaction.Succeed(completed.Value.Id, TransitionSources.Engine, now);
                await _db.SaveChangesAsync(cancellationToken);
                return false;
            }

            if (completed.Error!.Code == LedgerErrorCodes.PendingExpired)
            {
                // The provider paid out but the hold lapsed and the funds were released: the merchant's balance may now
                // be overstated. Only an operator can resolve this (e.g. by a manual, audited debit).
                LogHoldExpiredAfterSuccess(transaction.Id);
                FlagAttention(transaction, "hold_expired_before_completion", now);
                transaction.ScheduleNextAction(null, now);
                await _db.SaveChangesAsync(cancellationToken);
                return false;
            }

            return await RetryLaterAsync(transaction, "complete", completed.Error.Code, cancellationToken);
        }

        Result released = await _ledger.ReleasePayoutAsync(transaction, $"Provider rejected payout ({attempt.ErrorCode ?? "unspecified"})", cancellationToken);
        if (released.IsFailure)
        {
            return await RetryLaterAsync(transaction, "release", released.Error!.Code, cancellationToken);
        }

        transaction.Fail(
            TransactionFailureCodes.ProviderRejected,
            attempt.ErrorMessage ?? attempt.ErrorCode ?? "The provider rejected the payout.",
            TransitionSources.Engine,
            _timeProvider.GetUtcNow());
        await _db.SaveChangesAsync(cancellationToken);
        return false;
    }

    private async Task<bool> BeginCollectionAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        transaction.TransitionTo(TransactionStatus.Processing, "awaiting_ledger_posting", TransitionSources.Engine, now);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<bool> PostCollectionAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        Result<LedgerTransactionDto> posted = await _ledger.PostCollectionAsync(transaction, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (posted.IsSuccess)
        {
            transaction.Succeed(posted.Value.Id, TransitionSources.Engine, now);
            await _db.SaveChangesAsync(cancellationToken);
            return false;
        }

        // The money has arrived regardless; keep retrying, and tell an operator if the merchant balance cannot take it.
        if (posted.Error!.Code == LedgerErrorCodes.AccountNotActive)
        {
            FlagAttention(transaction, "merchant_balance_not_active", now);
        }

        return await RetryLaterAsync(transaction, "collect", posted.Error.Code, cancellationToken);
    }

    private async Task<bool> ClearScheduleAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        if (transaction.NextActionAt is not null)
        {
            transaction.ScheduleNextAction(null, _timeProvider.GetUtcNow());
            await _db.SaveChangesAsync(cancellationToken);
        }

        return false;
    }

    private async Task<bool> RetryLaterAsync(Transaction transaction, string step, string errorCode, CancellationToken cancellationToken)
    {
        LogLedgerStepFailed(transaction.Id, step, errorCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        transaction.ScheduleNextAction(now + _options.RecoveryDelay, now);
        await _db.SaveChangesAsync(cancellationToken);
        return false;
    }

    private void FlagAttention(Transaction transaction, string reason, DateTimeOffset now)
    {
        if (!transaction.FlagAttention(reason, now))
        {
            return;
        }

        LogAttentionRequired(transaction.Id, reason);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "transactions.attention_required", AuditOutcome.Failure, now, "transaction",
            transaction.Id.ToString(), new Dictionary<string, string?> { ["reason"] = reason, ["status"] = transaction.Status.ToString() }));
    }

    private TimeSpan InquiryDelay(int inquiryCount)
    {
        double factor = Math.Pow(2, Math.Min(inquiryCount, 20));
        double ticks = Math.Min(_options.InitialInquiryDelay.Ticks * factor, _options.MaxInquiryDelay.Ticks);
        return TimeSpan.FromTicks((long)ticks);
    }

    private async Task<ProviderResult> CallProviderAsync(
        Guid transactionId,
        Func<CancellationToken, Task<ProviderResult>> call,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ProviderCallTimeout);
        try
        {
            return await call(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogProviderCallFailed(transactionId, "timeout");
            return ProviderResult.Unknown("timeout", "The provider did not respond in time.");
        }
        catch (TimeoutException)
        {
            LogProviderCallFailed(transactionId, "timeout");
            return ProviderResult.Unknown("timeout", "The provider did not respond in time.");
        }
#pragma warning disable CA1031 // Any provider fault leaves the outcome unknown; it must never be mistaken for a failure.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogProviderCallFailed(transactionId, ex.GetType().Name);
            return ProviderResult.Unknown("provider_error", "The provider call failed with an indeterminate outcome.");
        }
    }

    private async Task<IReadOnlyList<Guid>> ClaimDueAsync(int batchSize, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        await using IDbContextTransaction dbTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<Transaction> due = await _db.Transactions
            .FromSql($"""
                SELECT *, xmin FROM transactions.transactions
                WHERE next_action_at <= {now}
                ORDER BY next_action_at
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (Transaction transaction in due)
        {
            transaction.ScheduleNextAction(now + _options.Processing.LeaseDuration, now);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);
        _db.ChangeTracker.Clear();
        return due.Select(t => t.Id).ToList();
    }

    private async Task<Transaction?> LoadAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        return await _db.Transactions.Include(t => t.Attempts).SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
    }

    private static PayoutInstruction Instruction(Transaction transaction, ProviderAttempt attempt) => new(
        attempt.RequestReference,
        transaction.Amount,
        transaction.DestinationBankCode!,
        transaction.DestinationAccountNumber!,
        transaction.DestinationAccountName,
        transaction.Narration);

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing step for transaction {TransactionId} failed; it will be retried")]
    private partial void LogStepFailed(Exception exception, Guid transactionId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Transaction {TransactionId} was advanced concurrently; step abandoned")]
    private partial void LogConcurrentStep(Guid transactionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ledger step {Step} for transaction {TransactionId} failed with {ErrorCode}; will retry")]
    private partial void LogLedgerStepFailed(Guid transactionId, string step, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider call for transaction {TransactionId} ended without an outcome ({Reason}); outcome is unknown")]
    private partial void LogProviderCallFailed(Guid transactionId, string reason);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Transaction {TransactionId} received provider outcome {Reported} contradicting final outcome {Recorded}")]
    private partial void LogConflictingOutcome(Guid transactionId, ProviderAttemptStatus recorded, ProviderOutcome reported);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Payout {TransactionId} succeeded at the provider after its hold expired; merchant balance needs review")]
    private partial void LogHoldExpiredAfterSuccess(Guid transactionId);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Transaction {TransactionId} requires operator attention: {Reason}")]
    private partial void LogAttentionRequired(Guid transactionId, string reason);
}
