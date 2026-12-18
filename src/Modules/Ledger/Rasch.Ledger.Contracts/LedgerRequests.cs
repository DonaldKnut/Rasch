using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Contracts;

/// <param name="Code">Unique, lower-case account path, e.g. <c>liability:merchant:m_123:ngn:available</c>. See <see cref="LedgerAccountCodes"/>.</param>
public sealed record OpenAccountRequest(
    string Code,
    string Name,
    AccountType Type,
    Currency Currency,
    string? OwnerType = null,
    string? OwnerId = null,
    bool AllowNegativeBalance = false);

public sealed record EntryRequest(Guid AccountId, EntrySide Side, Money Amount);

/// <summary>
/// Common to every money-moving request. <see cref="IdempotencyKey"/> is global across the ledger, so callers must
/// namespace it (e.g. <c>payments:pay_123:capture</c>). <see cref="Reference"/> must also be globally unique.
/// </summary>
public interface ILedgerCommand
{
    string IdempotencyKey { get; }

    string Reference { get; }
}

public sealed record PostTransferRequest(
    string IdempotencyKey,
    string Reference,
    string Type,
    IReadOnlyList<EntryRequest> Entries,
    string? Description = null,
    IReadOnlyDictionary<string, string>? Metadata = null) : ILedgerCommand;

public sealed record CreatePendingTransferRequest(
    string IdempotencyKey,
    string Reference,
    string Type,
    Guid DebitAccountId,
    Guid CreditAccountId,
    Money Amount,
    DateTimeOffset ExpiresAt,
    string? Description = null,
    IReadOnlyDictionary<string, string>? Metadata = null) : ILedgerCommand;

/// <param name="Amount">Amount to post; <c>null</c> posts the full held amount. Any remainder is released.</param>
public sealed record PostPendingTransferRequest(
    string IdempotencyKey,
    string Reference,
    Guid PendingTransactionId,
    Money? Amount = null,
    string? Description = null) : ILedgerCommand;

public sealed record VoidPendingTransferRequest(Guid PendingTransactionId, string Reason);

public sealed record ReverseTransactionRequest(
    string IdempotencyKey,
    string Reference,
    Guid TransactionId,
    string Reason) : ILedgerCommand;
