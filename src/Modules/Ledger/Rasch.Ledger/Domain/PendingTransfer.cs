using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Domain;

/// <summary>
/// Lifecycle of a hold created by a <see cref="LedgerTransactionKind.Pending"/> journal transaction.
/// It moves exactly once from <see cref="PendingTransferStatus.Open"/> to a terminal status.
/// </summary>
internal sealed class PendingTransfer : AggregateRoot<Guid>
{
    public const int MaxReasonLength = 500;

    private PendingTransfer()
        : base(Guid.Empty)
    {
        CurrencyCode = string.Empty;
    }

    public Guid DebitAccountId { get; private set; }

    public Guid CreditAccountId { get; private set; }

    public long Amount { get; private set; }

    public string CurrencyCode { get; private set; }

    public PendingTransferStatus Status { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public long? PostedAmount { get; private set; }

    public Guid? ResolvedByTransactionId { get; private set; }

    public string? ResolutionReason { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public static PendingTransfer Open(Guid transactionId, Guid debitAccountId, Guid creditAccountId, long amount, string currencyCode, DateTimeOffset expiresAt) => new()
    {
        Id = transactionId,
        DebitAccountId = debitAccountId,
        CreditAccountId = creditAccountId,
        Amount = amount,
        CurrencyCode = currencyCode,
        Status = PendingTransferStatus.Open,
        ExpiresAt = expiresAt,
    };

    public bool IsExpiredAt(DateTimeOffset now) => Status == PendingTransferStatus.Open && now >= ExpiresAt;

    public void MarkPosted(Guid postingTransactionId, long postedAmount, DateTimeOffset now)
    {
        if (postedAmount <= 0 || postedAmount > Amount)
        {
            throw new ArgumentOutOfRangeException(nameof(postedAmount), postedAmount, "Posted amount must be positive and not exceed the held amount.");
        }

        Resolve(PendingTransferStatus.Posted, now, reason: null);
        PostedAmount = postedAmount;
        ResolvedByTransactionId = postingTransactionId;
        Raise(new PendingTransferResolved(Id, Status, postedAmount, now));
    }

    public void MarkVoided(string reason, DateTimeOffset now)
    {
        Resolve(PendingTransferStatus.Voided, now, reason);
        Raise(new PendingTransferResolved(Id, Status, null, now));
    }

    public void MarkExpired(DateTimeOffset now)
    {
        Resolve(PendingTransferStatus.Expired, now, "Expired");
        Raise(new PendingTransferResolved(Id, Status, null, now));
    }

    public PendingTransferDto ToDto()
    {
        Currency currency = Currency.FromCode(CurrencyCode);
        return new PendingTransferDto(
            Id,
            DebitAccountId,
            CreditAccountId,
            Money.FromMinorUnits(Amount, currency),
            Status,
            ExpiresAt,
            PostedAmount is { } posted ? Money.FromMinorUnits(posted, currency) : null,
            ResolvedByTransactionId,
            ResolvedAt);
    }

    private void Resolve(PendingTransferStatus status, DateTimeOffset now, string? reason)
    {
        if (Status != PendingTransferStatus.Open)
        {
            throw new InvalidOperationException($"Pending transfer {Id} is already {Status}.");
        }

        Status = status;
        ResolvedAt = now;
        ResolutionReason = reason is { Length: > MaxReasonLength } ? reason[..MaxReasonLength] : reason;
    }
}
