using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Contracts;

/// <summary>Stable error codes. Callers branch on these values; never change a published code.</summary>
public static class LedgerErrorCodes
{
    public const string InvalidRequest = "ledger.invalid_request";
    public const string AccountNotFound = "ledger.account_not_found";
    public const string AccountNotActive = "ledger.account_not_active";
    public const string AccountCodeTaken = "ledger.account_code_taken";
    public const string AccountNotEmpty = "ledger.account_not_empty";
    public const string CurrencyMismatch = "ledger.currency_mismatch";
    public const string Unbalanced = "ledger.unbalanced";
    public const string InsufficientFunds = "ledger.insufficient_funds";
    public const string IdempotencyKeyReused = "ledger.idempotency_key_reused";
    public const string DuplicateReference = "ledger.duplicate_reference";
    public const string TransactionNotFound = "ledger.transaction_not_found";
    public const string NotReversible = "ledger.not_reversible";
    public const string AlreadyReversed = "ledger.already_reversed";
    public const string PendingNotFound = "ledger.pending_not_found";
    public const string PendingAlreadyResolved = "ledger.pending_already_resolved";
    public const string PendingExpired = "ledger.pending_expired";
    public const string AmountExceedsPending = "ledger.amount_exceeds_pending";
}

public static class LedgerErrors
{
    public static Error InvalidRequest(string message) =>
        Error.Validation(LedgerErrorCodes.InvalidRequest, message);

    public static Error AccountNotFound(Guid accountId) =>
        Error.NotFound(LedgerErrorCodes.AccountNotFound, $"Ledger account {accountId} does not exist.");

    public static Error AccountNotFound(string code) =>
        Error.NotFound(LedgerErrorCodes.AccountNotFound, $"Ledger account '{code}' does not exist.");

    public static Error AccountNotActive(Guid accountId, AccountStatus status) =>
        Error.Conflict(LedgerErrorCodes.AccountNotActive, $"Ledger account {accountId} is {status}.");

    public static Error AccountCodeTaken(string code) =>
        Error.Conflict(LedgerErrorCodes.AccountCodeTaken, $"Ledger account code '{code}' is already in use.");

    public static Error AccountNotEmpty(Guid accountId) =>
        Error.Conflict(LedgerErrorCodes.AccountNotEmpty, $"Ledger account {accountId} has a non-zero balance or open holds.");

    public static Error CurrencyMismatch(Guid accountId, string accountCurrency, string requestedCurrency) =>
        Error.Validation(LedgerErrorCodes.CurrencyMismatch, $"Ledger account {accountId} is denominated in {accountCurrency}, not {requestedCurrency}.");

    public static Error Unbalanced(string currency) =>
        Error.Validation(LedgerErrorCodes.Unbalanced, $"Debits and credits do not balance in {currency}.");

    public static Error InsufficientFunds(Guid accountId) =>
        Error.Conflict(LedgerErrorCodes.InsufficientFunds, $"Ledger account {accountId} has insufficient available balance.");

    public static Error IdempotencyKeyReused(string idempotencyKey) =>
        Error.Conflict(LedgerErrorCodes.IdempotencyKeyReused, $"Idempotency key '{idempotencyKey}' was already used with a different request.");

    public static Error DuplicateReference(string reference) =>
        Error.Conflict(LedgerErrorCodes.DuplicateReference, $"Reference '{reference}' is already used by another transaction.");

    public static Error TransactionNotFound(Guid transactionId) =>
        Error.NotFound(LedgerErrorCodes.TransactionNotFound, $"Ledger transaction {transactionId} does not exist.");

    public static Error NotReversible(Guid transactionId, LedgerTransactionKind kind) =>
        Error.Conflict(LedgerErrorCodes.NotReversible, $"Ledger transaction {transactionId} of kind {kind} cannot be reversed.");

    public static Error AlreadyReversed(Guid transactionId) =>
        Error.Conflict(LedgerErrorCodes.AlreadyReversed, $"Ledger transaction {transactionId} has already been reversed.");

    public static Error PendingNotFound(Guid pendingTransactionId) =>
        Error.NotFound(LedgerErrorCodes.PendingNotFound, $"Pending transfer {pendingTransactionId} does not exist.");

    public static Error PendingAlreadyResolved(Guid pendingTransactionId, PendingTransferStatus status) =>
        Error.Conflict(LedgerErrorCodes.PendingAlreadyResolved, $"Pending transfer {pendingTransactionId} is already {status}.");

    public static Error PendingExpired(Guid pendingTransactionId) =>
        Error.Conflict(LedgerErrorCodes.PendingExpired, $"Pending transfer {pendingTransactionId} has expired and its funds were released.");

    public static Error AmountExceedsPending(Guid pendingTransactionId) =>
        Error.Validation(LedgerErrorCodes.AmountExceedsPending, $"Amount exceeds the amount held by pending transfer {pendingTransactionId}.");
}
