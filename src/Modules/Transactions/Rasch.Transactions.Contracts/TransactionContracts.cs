using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Transactions.Contracts;

/// <summary>
/// Transaction processing for other modules and API surfaces. Every operation is idempotent; none of them moves money
/// outside the ledger's balanced, idempotent postings.
/// </summary>
public interface ITransactionProcessor
{
    /// <summary>
    /// Validates the payout, records it and reserves the gross amount (amount + fee) on the merchant's available balance.
    /// Sending to the provider happens asynchronously. Insufficient funds yields a <see cref="TransactionStatus.Failed"/>
    /// transaction (not an error), so replays of the same idempotency key return the same outcome.
    /// </summary>
    Task<Result<TransactionDto>> InitiatePayoutAsync(InitiatePayoutCommand command, CancellationToken cancellationToken);

    /// <summary>Records money a provider reports as received for a business. Idempotent on (provider, provider reference).</summary>
    Task<Result<TransactionDto>> RecordInboundCreditAsync(RecordInboundCreditCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a succeeded collection's net amount from the merchant's pending to available balance. Intended to be called
    /// by settlement reconciliation once an external statement confirms the funds; idempotent.
    /// </summary>
    Task<Result<TransactionDto>> SettleCollectionAsync(Guid transactionId, CancellationToken cancellationToken);

    /// <summary>Applies an asynchronous provider report (e.g. a verified webhook) about one of our instructions.</summary>
    Task<Result<TransactionDto>> ApplyProviderReportAsync(ProviderReport report, CancellationToken cancellationToken);

    Task<Result<TransactionDto>> GetAsync(Guid businessId, Guid transactionId, CancellationToken cancellationToken);
}

public sealed record PayoutDestination(string BankCode, string AccountNumber, string? AccountName = null);

/// <param name="IdempotencyKey">Scoped to the business. Repeating it with the same request returns the original transaction.</param>
/// <param name="Reference">Merchant reference, unique per business. Generated when omitted.</param>
public sealed record InitiatePayoutCommand(
    Guid BusinessId,
    string IdempotencyKey,
    Money Amount,
    PayoutDestination Destination,
    string? Reference = null,
    string? Narration = null);

public sealed record RecordInboundCreditCommand(
    Guid BusinessId,
    string Provider,
    string ProviderReference,
    Money Amount,
    string? Narration = null);

/// <param name="RequestReference">The reference we sent with the instruction (the provider attempt reference).</param>
public sealed record ProviderReport(
    string Provider,
    string RequestReference,
    ProviderOutcome Outcome,
    string? ProviderReference = null,
    string? ErrorCode = null,
    string? Message = null);

/// <param name="WasReplayed">True when an idempotent repeat returned an existing transaction.</param>
public sealed record TransactionDto(
    Guid Id,
    Guid BusinessId,
    TransactionKind Kind,
    TransactionStatus Status,
    Money Amount,
    Money Fee,
    string Reference,
    PayoutDestination? Destination,
    string? Narration,
    string? Provider,
    string? FailureCode,
    string? FailureMessage,
    bool RequiresAttention,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt,
    bool WasReplayed = false);

public sealed record StateTransitionDto(TransactionStatus? From, TransactionStatus To, string Reason, string Source, DateTimeOffset OccurredAt);

public sealed record ProviderAttemptDto(
    Guid Id,
    int Number,
    string Provider,
    string RequestReference,
    string? ProviderReference,
    ProviderAttemptStatus Status,
    string? ErrorCode,
    int InquiryCount,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? CompletedAt);

/// <summary>Operations view: the full, append-only history behind a transaction.</summary>
public sealed record TransactionDetailDto(
    TransactionDto Transaction,
    string? AttentionReason,
    Guid? HoldLedgerTransactionId,
    Guid? LedgerTransactionId,
    Guid? SettlementLedgerTransactionId,
    DateTimeOffset? NextActionAt,
    IReadOnlyList<StateTransitionDto> History,
    IReadOnlyList<ProviderAttemptDto> Attempts);

public sealed record TransactionCreated(Guid TransactionId, Guid BusinessId, TransactionKind Kind, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record TransactionStatusChanged(
    Guid TransactionId,
    Guid BusinessId,
    TransactionKind Kind,
    TransactionStatus? From,
    TransactionStatus To,
    DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

/// <summary>An operator must look at this transaction; it may involve money whose position is uncertain.</summary>
public sealed record TransactionRequiresAttention(Guid TransactionId, Guid BusinessId, string Reason, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

/// <summary>Stable error codes. Never change a published value.</summary>
public static class TransactionErrorCodes
{
    public const string InvalidRequest = "transactions.invalid_request";
    public const string NotFound = "transactions.not_found";
    public const string BusinessNotFound = "transactions.business_not_found";
    public const string BusinessNotActive = "transactions.business_not_active";
    public const string CurrencyNotSupported = "transactions.currency_not_supported";
    public const string AmountOutOfRange = "transactions.amount_out_of_range";
    public const string IdempotencyKeyReused = "transactions.idempotency_key_reused";
    public const string DuplicateReference = "transactions.duplicate_reference";
    public const string NoProviderAvailable = "transactions.no_provider_available";
    public const string UnknownProvider = "transactions.unknown_provider";
    public const string AttemptNotFound = "transactions.attempt_not_found";
    public const string NotSettleable = "transactions.not_settleable";
    public const string ConcurrentUpdate = "transactions.concurrent_update";
}

/// <summary>Codes recorded on failed transactions (not request errors).</summary>
public static class TransactionFailureCodes
{
    public const string InsufficientFunds = "insufficient_funds";
    public const string AccountUnavailable = "account_unavailable";
    public const string ProviderRejected = "provider_rejected";
}

public static class TransactionErrors
{
    public static Error InvalidRequest(string message) => Error.Validation(TransactionErrorCodes.InvalidRequest, message);

    public static Error NotFound(Guid id) => Error.NotFound(TransactionErrorCodes.NotFound, $"Transaction {id} does not exist.");

    public static Error BusinessNotFound(Guid id) => Error.NotFound(TransactionErrorCodes.BusinessNotFound, $"Business {id} does not exist.");

    public static readonly Error BusinessNotActive =
        Error.Forbidden(TransactionErrorCodes.BusinessNotActive, "The business must be verified and active to move money.");

    public static Error CurrencyNotSupported(string currency) =>
        Error.Validation(TransactionErrorCodes.CurrencyNotSupported, $"The business does not settle in {currency}.");

    public static Error AmountOutOfRange(string message) => Error.Validation(TransactionErrorCodes.AmountOutOfRange, message);

    public static readonly Error IdempotencyKeyReused =
        Error.Failure(TransactionErrorCodes.IdempotencyKeyReused, "This idempotency key was already used with a different request.");

    public static Error DuplicateReference(string reference) =>
        Error.Conflict(TransactionErrorCodes.DuplicateReference, $"Reference '{reference}' is already used by another transaction.");

    public static readonly Error NoProviderAvailable =
        Error.Failure(TransactionErrorCodes.NoProviderAvailable, "No payout provider is available for this environment.");

    public static Error UnknownProvider(string provider) =>
        Error.Validation(TransactionErrorCodes.UnknownProvider, $"Provider '{provider}' is not configured for this environment.");

    public static Error AttemptNotFound(string requestReference) =>
        Error.NotFound(TransactionErrorCodes.AttemptNotFound, $"No provider attempt has reference '{requestReference}'.");

    public static readonly Error ConcurrentUpdate =
        Error.Conflict(TransactionErrorCodes.ConcurrentUpdate, "The resource was changed concurrently; retry the request.");

    public static Error NotSettleable(TransactionStatus status) =>
        Error.Conflict(TransactionErrorCodes.NotSettleable, $"Only succeeded collections can be settled; this transaction is {status}.");
}
