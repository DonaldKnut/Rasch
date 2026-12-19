using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;
using Rasch.Transactions.Contracts;

namespace Rasch.Transactions.Domain;

/// <summary>
/// A money movement and its lifecycle. The transaction records intent and outcome; balances only ever change through
/// idempotent ledger postings whose keys derive from <see cref="Entity{TId}.Id"/>, so every step can be retried safely.
/// <see cref="NextActionAt"/> is when the processing engine should next look at it; <c>null</c> means nothing is due.
/// </summary>
internal sealed class Transaction : AggregateRoot<Guid>
{
    public const int MaxReferenceLength = 100;
    public const int MaxIdempotencyKeyLength = 255;
    public const int MaxNarrationLength = 100;
    public const int MaxFailureMessageLength = 500;
    public const int MaxCodeLength = 100;
    public const int MaxProviderLength = 50;
    public const int MaxExternalReferenceLength = 200;

    private readonly List<StateTransition> _history = [];
    private readonly List<ProviderAttempt> _attempts = [];

    private Transaction()
        : base(Guid.Empty)
    {
        Reference = string.Empty;
        CurrencyCode = string.Empty;
    }

    private Transaction(Guid id, Guid businessId, TransactionKind kind, Money amount, Money fee, string reference, DateTimeOffset now)
        : base(id)
    {
        BusinessId = businessId;
        Kind = kind;
        Status = TransactionStatus.Created;
        AmountMinor = amount.MinorUnits;
        FeeMinor = fee.MinorUnits;
        CurrencyCode = amount.Currency.Code;
        Reference = reference;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid BusinessId { get; private set; }

    public TransactionKind Kind { get; private set; }

    public TransactionStatus Status { get; private set; }

    public long AmountMinor { get; private set; }

    public long FeeMinor { get; private set; }

    public string CurrencyCode { get; private set; }

    public string Reference { get; private set; }

    /// <summary>Merchant idempotency key (payouts only).</summary>
    public string? IdempotencyKey { get; private set; }

    /// <summary>SHA-256 of the canonical request, used to detect idempotency key reuse with different parameters.</summary>
    public string? RequestHash { get; private set; }

    public string? DestinationBankCode { get; private set; }

    public string? DestinationAccountNumber { get; private set; }

    public string? DestinationAccountName { get; private set; }

    public string? Narration { get; private set; }

    /// <summary>Provider that carries (payouts) or reported (collections) the money.</summary>
    public string Provider { get; private set; } = string.Empty;

    /// <summary>The provider's identifier for an inbound credit (collections only).</summary>
    public string? ExternalReference { get; private set; }

    public Guid? HoldLedgerTransactionId { get; private set; }

    public Guid? LedgerTransactionId { get; private set; }

    public Guid? SettlementLedgerTransactionId { get; private set; }

    public DateTimeOffset? NextActionAt { get; private set; }

    public bool RequiresAttention { get; private set; }

    public string? AttentionReason { get; private set; }

    public string? FailureCode { get; private set; }

    public string? FailureMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public IReadOnlyList<StateTransition> History => _history;

    public IReadOnlyList<ProviderAttempt> Attempts => _attempts;

    public Currency Currency => Currency.FromCode(CurrencyCode);

    public Money Amount => Money.FromMinorUnits(AmountMinor, Currency);

    public Money Fee => Money.FromMinorUnits(FeeMinor, Currency);

    /// <summary>Payouts: what leaves the merchant's balance (amount + fee).</summary>
    public Money Gross => Amount + Fee;

    /// <summary>Collections: what the merchant is credited (amount − fee).</summary>
    public Money Net => Amount - Fee;

    public ProviderAttempt? CurrentAttempt => _attempts.Count == 0 ? null : _attempts.MaxBy(a => a.Number);

    public static Transaction NewPayout(
        Guid businessId,
        string idempotencyKey,
        string requestHash,
        string? reference,
        Money amount,
        Money fee,
        PayoutDestination destination,
        string? narration,
        string provider,
        DateTimeOffset now,
        DateTimeOffset recoverAt)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!amount.IsPositive || fee.IsNegative)
        {
            throw new ArgumentException("A payout needs a positive amount and a non-negative fee.", nameof(amount));
        }

        Guid id = Guid.CreateVersion7(now);
        var transaction = new Transaction(id, businessId, TransactionKind.Payout, amount, fee, reference ?? GeneratedReference(id), now)
        {
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            DestinationBankCode = destination.BankCode,
            DestinationAccountNumber = destination.AccountNumber,
            DestinationAccountName = destination.AccountName,
            Narration = narration,
            Provider = provider,
            NextActionAt = recoverAt,
        };
        transaction.Record(null, TransactionStatus.Created, "payout_requested", TransitionSources.Api, now);
        transaction.Raise(new TransactionCreated(id, businessId, TransactionKind.Payout, now));
        return transaction;
    }

    public static Transaction NewCollection(
        Guid businessId,
        string provider,
        string externalReference,
        Money amount,
        Money fee,
        string? narration,
        DateTimeOffset now,
        DateTimeOffset recoverAt)
    {
        if (!amount.IsPositive || fee.IsNegative || fee.MinorUnits > amount.MinorUnits)
        {
            throw new ArgumentException("A collection needs a positive amount and a fee between zero and the amount.", nameof(amount));
        }

        Guid id = Guid.CreateVersion7(now);
        var transaction = new Transaction(id, businessId, TransactionKind.Collection, amount, fee, GeneratedReference(id), now)
        {
            Provider = provider,
            ExternalReference = externalReference,
            Narration = narration,
            NextActionAt = recoverAt,
        };
        transaction.Record(null, TransactionStatus.Created, "credit_reported", TransitionSources.ProviderReport, now);
        transaction.Raise(new TransactionCreated(id, businessId, TransactionKind.Collection, now));
        // Stay Created until the engine posts the credit; one SaveChanges must not insert two history rows
        // whose database identity order is undefined.
        return transaction;
    }

    public void TransitionTo(TransactionStatus to, string reason, string source, DateTimeOffset now)
    {
        if (!TransactionLifecycle.CanTransition(Status, to))
        {
            throw new InvalidTransactionTransitionException(Id, Status, to);
        }

        TransactionStatus from = Status;
        Status = to;
        UpdatedAt = now;
        if (to is TransactionStatus.Succeeded or TransactionStatus.Failed)
        {
            CompletedAt = now;
        }

        if (TransactionLifecycle.IsOutcomeFinal(to))
        {
            NextActionAt = null;
        }

        Record(from, to, reason, source, now);
    }

    /// <summary>The gross amount is held on the merchant's balance; the payout may now be sent.</summary>
    public void MarkReserved(Guid holdLedgerTransactionId, DateTimeOffset now)
    {
        RequireKind(TransactionKind.Payout);
        HoldLedgerTransactionId = holdLedgerTransactionId;
        TransitionTo(TransactionStatus.Submitted, "funds_reserved", TransitionSources.Engine, now);
        NextActionAt = now;
    }

    public void Fail(string failureCode, string? failureMessage, string source, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureCode);
        FailureCode = Truncate(failureCode, MaxCodeLength);
        FailureMessage = failureMessage is null ? null : Truncate(failureMessage, MaxFailureMessageLength);
        TransitionTo(TransactionStatus.Failed, FailureCode, source, now);
    }

    /// <summary>
    /// Records a new provider attempt before the provider is called. Failover to another attempt is only allowed when
    /// every earlier attempt failed definitively; an attempt with an unknown outcome may have moved money.
    /// </summary>
    public ProviderAttempt StartAttempt(string provider, DateTimeOffset now, DateTimeOffset recoverAt)
    {
        RequireKind(TransactionKind.Payout);
        if (Status != TransactionStatus.Submitted)
        {
            throw new InvalidOperationException($"Transaction {Id} is {Status}; only submitted payouts can be sent.");
        }

        if (_attempts.Any(a => a.Status != ProviderAttemptStatus.Failed))
        {
            throw new InvalidOperationException($"Transaction {Id} has an attempt that did not fail definitively; it must not be resubmitted.");
        }

        var attempt = ProviderAttempt.Start(Id, _attempts.Count + 1, provider, now);
        _attempts.Add(attempt);
        TransitionTo(TransactionStatus.Processing, "submitted_to_provider", TransitionSources.Engine, now);
        NextActionAt = recoverAt;
        return attempt;
    }

    public void MarkOutcomeUnknown(string source, DateTimeOffset now)
    {
        if (Status == TransactionStatus.Processing)
        {
            TransitionTo(TransactionStatus.Unknown, "provider_outcome_unknown", source, now);
        }
    }

    public void Succeed(Guid ledgerTransactionId, string source, DateTimeOffset now)
    {
        LedgerTransactionId = ledgerTransactionId;
        TransitionTo(TransactionStatus.Succeeded, Kind == TransactionKind.Payout ? "provider_confirmed" : "ledger_posted", source, now);
    }

    /// <param name="settlementLedgerTransactionId"><c>null</c> when there was nothing to move (the whole amount was fee).</param>
    public void Settle(Guid? settlementLedgerTransactionId, DateTimeOffset now)
    {
        RequireKind(TransactionKind.Collection);
        SettlementLedgerTransactionId = settlementLedgerTransactionId;
        TransitionTo(TransactionStatus.Settled, "settlement_confirmed", TransitionSources.Settlement, now);
    }

    public void ScheduleNextAction(DateTimeOffset? at, DateTimeOffset now)
    {
        NextActionAt = at;
        UpdatedAt = now;
    }

    /// <returns><c>true</c> if this call raised the flag; an already-flagged transaction keeps its first reason.</returns>
    public bool FlagAttention(string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (RequiresAttention)
        {
            return false;
        }

        RequiresAttention = true;
        AttentionReason = Truncate(reason, MaxFailureMessageLength);
        UpdatedAt = now;
        Raise(new TransactionRequiresAttention(Id, BusinessId, AttentionReason, now));
        return true;
    }

    private void Record(TransactionStatus? from, TransactionStatus to, string reason, string source, DateTimeOffset now)
    {
        _history.Add(StateTransition.Create(Id, from, to, reason, source, now));
        if (from is not null)
        {
            Raise(new TransactionStatusChanged(Id, BusinessId, Kind, from, to, now));
        }
    }

    private void RequireKind(TransactionKind kind)
    {
        if (Kind != kind)
        {
            throw new InvalidOperationException($"Transaction {Id} is a {Kind}, not a {kind}.");
        }
    }

    private static string GeneratedReference(Guid id) => $"txn_{id:N}";

    private static string Truncate(string value, int length) => value.Length > length ? value[..length] : value;
}

internal static class TransitionSources
{
    public const string Api = "api";
    public const string Engine = "engine";
    public const string ProviderReport = "provider_report";
    public const string Settlement = "settlement";
}
