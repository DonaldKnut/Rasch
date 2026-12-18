using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Contracts;

public sealed record LedgerAccountDto(
    Guid Id,
    string Code,
    string Name,
    AccountType Type,
    EntrySide NormalSide,
    Currency Currency,
    AccountStatus Status,
    string? OwnerType,
    string? OwnerId,
    bool AllowNegativeBalance,
    DateTimeOffset CreatedAt);

public sealed record LedgerEntryDto(Guid Id, long Sequence, Guid AccountId, EntrySide Side, Money Amount);

/// <param name="WasReplayed">True when this result was returned for a repeated idempotency key; no new financial effect occurred.</param>
public sealed record LedgerTransactionDto(
    Guid Id,
    string Reference,
    string IdempotencyKey,
    LedgerTransactionKind Kind,
    string Type,
    string? Description,
    Guid? PendingTransactionId,
    Guid? ReversesTransactionId,
    DateTimeOffset PostedAt,
    IReadOnlyList<LedgerEntryDto> Entries,
    bool WasReplayed);

public sealed record PendingTransferDto(
    Guid TransactionId,
    Guid DebitAccountId,
    Guid CreditAccountId,
    Money Amount,
    PendingTransferStatus Status,
    DateTimeOffset ExpiresAt,
    Money? PostedAmount,
    Guid? ResolvedByTransactionId,
    DateTimeOffset? ResolvedAt);

/// <summary>
/// Balances of one account. <see cref="Posted"/> and <see cref="Available"/> are expressed on the account's normal side:
/// a positive available balance on a merchant liability account is money the platform owes the merchant and may release.
/// </summary>
public sealed record AccountBalanceDto(
    Guid AccountId,
    Currency Currency,
    EntrySide NormalSide,
    Money DebitsPosted,
    Money CreditsPosted,
    Money DebitsPending,
    Money CreditsPending,
    Money Posted,
    Money Available,
    long Version);

public sealed record StatementLineDto(
    long Sequence,
    Guid EntryId,
    Guid TransactionId,
    string Reference,
    LedgerTransactionKind Kind,
    string Type,
    EntrySide Side,
    Money Amount,
    DateTimeOffset PostedAt);

public sealed record AccountStatementDto(Guid AccountId, IReadOnlyList<StatementLineDto> Lines, long? NextCursor);

public sealed record TrialBalanceLineDto(Guid AccountId, string Code, AccountType Type, Money DebitsPosted, Money CreditsPosted);

public sealed record TrialBalanceDto(Currency Currency, IReadOnlyList<TrialBalanceLineDto> Lines, Money TotalDebits, Money TotalCredits)
{
    public bool IsBalanced => TotalDebits.Equals(TotalCredits);
}

public sealed record BalanceDriftDto(
    Guid AccountId,
    long StoredDebitsPosted,
    long ExpectedDebitsPosted,
    long StoredCreditsPosted,
    long ExpectedCreditsPosted,
    long StoredDebitsPending,
    long ExpectedDebitsPending,
    long StoredCreditsPending,
    long ExpectedCreditsPending);

public sealed record LedgerIntegrityReportDto(
    DateTimeOffset CheckedAt,
    IReadOnlyList<BalanceDriftDto> BalanceDrifts,
    IReadOnlyList<Guid> UnbalancedTransactionIds)
{
    public bool IsHealthy => BalanceDrifts.Count == 0 && UnbalancedTransactionIds.Count == 0;
}
