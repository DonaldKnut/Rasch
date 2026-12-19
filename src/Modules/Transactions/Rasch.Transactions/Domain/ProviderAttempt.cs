using Rasch.SharedKernel.Domain;
using Rasch.Transactions.Contracts;

namespace Rasch.Transactions.Domain;

/// <summary>Append-only record of one status change. Rows are protected from update and delete by a database trigger.</summary>
internal sealed class StateTransition : Entity<Guid>
{
    public const int MaxReasonLength = 100;

    private StateTransition()
        : base(Guid.Empty)
    {
        Reason = string.Empty;
        Source = string.Empty;
    }

    /// <summary>Database-assigned, strictly increasing; orders history reliably even within one timestamp.</summary>
    public long Sequence { get; private set; }

    public Guid TransactionId { get; private set; }

    public TransactionStatus? FromStatus { get; private set; }

    public TransactionStatus ToStatus { get; private set; }

    public string Reason { get; private set; }

    public string Source { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static StateTransition Create(Guid transactionId, TransactionStatus? from, TransactionStatus to, string reason, string source, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TransactionId = transactionId,
        FromStatus = from,
        ToStatus = to,
        Reason = reason.Length > MaxReasonLength ? reason[..MaxReasonLength] : reason,
        Source = source,
        OccurredAt = now,
    };
}

/// <summary>
/// One instruction sent to a provider. The attempt is persisted as <see cref="ProviderAttemptStatus.Pending"/> before
/// the call, so a crash mid-call leaves evidence that the instruction may have been delivered. Its
/// <see cref="RequestReference"/> is what we send as the provider-side idempotency reference.
/// Once <see cref="ProviderAttemptStatus.Succeeded"/> or <see cref="ProviderAttemptStatus.Failed"/>, it never changes.
/// </summary>
internal sealed class ProviderAttempt : Entity<Guid>
{
    public const int MaxReferenceLength = 200;

    private ProviderAttempt()
        : base(Guid.Empty)
    {
        Provider = string.Empty;
        RequestReference = string.Empty;
    }

    public Guid TransactionId { get; private set; }

    public int Number { get; private set; }

    public string Provider { get; private set; }

    public string RequestReference { get; private set; }

    public string? ProviderReference { get; private set; }

    public ProviderAttemptStatus Status { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int InquiryCount { get; private set; }

    public DateTimeOffset? LastInquiryAt { get; private set; }

    public bool IsResolved => Status is ProviderAttemptStatus.Succeeded or ProviderAttemptStatus.Failed;

    public static ProviderAttempt Start(Guid transactionId, int number, string provider, DateTimeOffset now)
    {
        Guid id = Guid.CreateVersion7(now);
        return new ProviderAttempt
        {
            Id = id,
            TransactionId = transactionId,
            Number = number,
            Provider = provider,
            RequestReference = $"rsh_{id:N}",
            Status = ProviderAttemptStatus.Pending,
            SubmittedAt = now,
        };
    }

    /// <summary>Applies a provider outcome. Returns <c>false</c> if it contradicts an already-final outcome (which is kept).</summary>
    public bool Apply(ProviderOutcome outcome, string? providerReference, string? errorCode, string? message, DateTimeOffset now)
    {
        ProviderAttemptStatus target = outcome switch
        {
            ProviderOutcome.Succeeded => ProviderAttemptStatus.Succeeded,
            ProviderOutcome.Failed => ProviderAttemptStatus.Failed,
            ProviderOutcome.Pending => ProviderAttemptStatus.Pending,
            ProviderOutcome.Unknown => ProviderAttemptStatus.Unknown,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown provider outcome."),
        };

        if (IsResolved)
        {
            return target == Status || target is ProviderAttemptStatus.Pending or ProviderAttemptStatus.Unknown;
        }

        if (!string.IsNullOrWhiteSpace(providerReference))
        {
            ProviderReference = Truncate(providerReference, MaxReferenceLength);
        }

        Status = target;
        if (target is ProviderAttemptStatus.Failed or ProviderAttemptStatus.Unknown)
        {
            ErrorCode = errorCode is null ? null : Truncate(errorCode, Transaction.MaxCodeLength);
            ErrorMessage = message is null ? null : Truncate(message, Transaction.MaxFailureMessageLength);
        }

        if (IsResolved)
        {
            CompletedAt = now;
        }

        return true;
    }

    public void RecordInquiry(DateTimeOffset now)
    {
        InquiryCount++;
        LastInquiryAt = now;
    }

    private static string Truncate(string value, int length) => value.Length > length ? value[..length] : value;
}
