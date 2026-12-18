namespace Rasch.Ledger.Contracts;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5,
}

public enum EntrySide
{
    Debit = 1,
    Credit = 2,
}

public enum AccountStatus
{
    Active = 1,

    /// <summary>No new postings or holds; reversals are still permitted so erroneous or fraudulent credits can be corrected.</summary>
    Frozen = 2,

    /// <summary>Terminal. Only reachable with zero posted balance and no open holds.</summary>
    Closed = 3,
}

public enum LedgerTransactionKind
{
    /// <summary>Immediately posted multi-leg transfer.</summary>
    Posted = 1,

    /// <summary>Two-leg hold that reserves funds until posted, voided or expired.</summary>
    Pending = 2,

    /// <summary>Posting (full or partial) of a previously created hold.</summary>
    PostPending = 3,

    /// <summary>Mirror of a posted transaction, used to correct it.</summary>
    Reversal = 4,
}

public enum PendingTransferStatus
{
    Open = 1,
    Posted = 2,
    Voided = 3,
    Expired = 4,
}

public static class AccountTypeExtensions
{
    /// <summary>Assets and expenses increase with debits; liabilities, equity and revenue increase with credits.</summary>
    public static EntrySide NormalSide(this AccountType type) => type switch
    {
        AccountType.Asset or AccountType.Expense => EntrySide.Debit,
        AccountType.Liability or AccountType.Equity or AccountType.Revenue => EntrySide.Credit,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown account type."),
    };
}
