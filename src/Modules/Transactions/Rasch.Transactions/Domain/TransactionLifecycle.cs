using System.Collections.Frozen;
using Rasch.Transactions.Contracts;

namespace Rasch.Transactions.Domain;

/// <summary>
/// The only permitted status changes. Anything else is a bug and throws. <see cref="TransactionStatus.Unknown"/> can only
/// be left for a definitive outcome; nothing moves a transaction back to an earlier stage.
/// </summary>
internal static class TransactionLifecycle
{
    private static readonly FrozenDictionary<TransactionStatus, FrozenSet<TransactionStatus>> Allowed =
        new Dictionary<TransactionStatus, FrozenSet<TransactionStatus>>
        {
            [TransactionStatus.Created] = Set(TransactionStatus.Submitted, TransactionStatus.Processing, TransactionStatus.Failed),
            [TransactionStatus.Submitted] = Set(TransactionStatus.Processing, TransactionStatus.Failed),
            [TransactionStatus.Processing] = Set(TransactionStatus.Succeeded, TransactionStatus.Failed, TransactionStatus.Unknown),
            [TransactionStatus.Unknown] = Set(TransactionStatus.Succeeded, TransactionStatus.Failed),
            [TransactionStatus.Succeeded] = Set(TransactionStatus.Settled, TransactionStatus.Reversed),
            [TransactionStatus.Settled] = Set(TransactionStatus.PartiallyRefunded, TransactionStatus.Refunded, TransactionStatus.Reversed),
            [TransactionStatus.PartiallyRefunded] = Set(TransactionStatus.PartiallyRefunded, TransactionStatus.Refunded),
            [TransactionStatus.Failed] = Set(),
            [TransactionStatus.Refunded] = Set(),
            [TransactionStatus.Reversed] = Set(),
        }.ToFrozenDictionary();

    public static bool CanTransition(TransactionStatus from, TransactionStatus to) =>
        Allowed.TryGetValue(from, out FrozenSet<TransactionStatus>? next) && next.Contains(to);

    public static IReadOnlySet<TransactionStatus> NextStates(TransactionStatus from) =>
        Allowed.TryGetValue(from, out FrozenSet<TransactionStatus>? next) ? next : FrozenSet<TransactionStatus>.Empty;

    /// <summary>The outcome is final and no further processing (by the engine) is expected.</summary>
    public static bool IsOutcomeFinal(TransactionStatus status) =>
        status is not (TransactionStatus.Created or TransactionStatus.Submitted or TransactionStatus.Processing or TransactionStatus.Unknown);

    private static FrozenSet<TransactionStatus> Set(params TransactionStatus[] statuses) => statuses.ToFrozenSet();
}

internal sealed class InvalidTransactionTransitionException : InvalidOperationException
{
    public InvalidTransactionTransitionException(Guid transactionId, TransactionStatus from, TransactionStatus to)
        : base($"Transaction {transactionId} cannot move from {from} to {to}.")
    {
    }
}
