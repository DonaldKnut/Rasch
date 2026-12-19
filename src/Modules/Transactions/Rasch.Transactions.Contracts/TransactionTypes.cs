namespace Rasch.Transactions.Contracts;

public enum TransactionKind
{
    /// <summary>Money received for a merchant (e.g. a bank transfer into a collection account).</summary>
    Collection = 1,

    /// <summary>Money sent from a merchant's available balance to a bank account.</summary>
    Payout = 2,
}

/// <summary>
/// Lifecycle of a transaction. <see cref="Unknown"/> means the provider outcome could not be determined; it is never
/// treated as failure, because the money may have moved. Only inquiry or a provider report resolves it.
/// </summary>
public enum TransactionStatus
{
    Created = 1,

    /// <summary>Funds reserved; waiting to be sent to a provider.</summary>
    Submitted = 2,

    /// <summary>Sent to (or reported by) a provider; outcome not yet final.</summary>
    Processing = 3,

    Succeeded = 4,
    Failed = 5,
    Unknown = 6,

    /// <summary>Confirmed against settlement; funds available to the merchant.</summary>
    Settled = 7,

    PartiallyRefunded = 8,
    Refunded = 9,
    Reversed = 10,
}

public enum ProviderAttemptStatus
{
    /// <summary>Recorded before the provider is called. Never resubmitted: a stale pending attempt is resolved by inquiry.</summary>
    Pending = 1,

    Succeeded = 2,

    /// <summary>The provider definitively rejected or failed the instruction; no money moved.</summary>
    Failed = 3,

    /// <summary>Timeout, transport error or ambiguous response; the money may or may not have moved.</summary>
    Unknown = 4,
}

/// <summary>Outcome reported by a provider for one instruction.</summary>
public enum ProviderOutcome
{
    Succeeded = 1,
    Failed = 2,

    /// <summary>Accepted by the provider but not final yet.</summary>
    Pending = 3,

    Unknown = 4,
}
