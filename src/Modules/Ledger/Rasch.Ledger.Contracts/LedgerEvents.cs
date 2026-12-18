using Rasch.SharedKernel.Domain;

namespace Rasch.Ledger.Contracts;

public sealed record LedgerAccountOpened(
    Guid AccountId,
    string Code,
    string Currency,
    AccountType Type,
    DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record LedgerAccountStatusChanged(
    Guid AccountId,
    AccountStatus Status,
    string Reason,
    DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record LedgerTransactionRecorded(
    Guid TransactionId,
    string Reference,
    LedgerTransactionKind Kind,
    string Type,
    Guid? PendingTransactionId,
    Guid? ReversesTransactionId,
    DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record PendingTransferResolved(
    Guid PendingTransactionId,
    PendingTransferStatus Status,
    long? PostedAmountMinorUnits,
    DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);
