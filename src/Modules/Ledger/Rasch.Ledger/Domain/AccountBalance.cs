using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Domain;

/// <summary>
/// Running totals for one account, maintained in the same database transaction as the entries that change them.
/// Totals only ever grow, except pending totals which shrink when a hold is posted, voided or expires.
/// </summary>
internal sealed class AccountBalance
{
    private AccountBalance()
    {
        CurrencyCode = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public string CurrencyCode { get; private set; }

    public long DebitsPending { get; private set; }

    public long DebitsPosted { get; private set; }

    public long CreditsPending { get; private set; }

    public long CreditsPosted { get; private set; }

    public long Version { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static AccountBalance OpenFor(LedgerAccount account, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new AccountBalance { AccountId = account.Id, CurrencyCode = account.CurrencyCode, UpdatedAt = now };
    }

    /// <summary>Balance on the normal side, counting only posted amounts.</summary>
    public long Posted(EntrySide normalSide) => normalSide == EntrySide.Credit
        ? checked(CreditsPosted - DebitsPosted)
        : checked(DebitsPosted - CreditsPosted);

    /// <summary>
    /// Posted balance minus outgoing holds. Incoming holds are not spendable until posted.
    /// </summary>
    public long Available(EntrySide normalSide) => normalSide == EntrySide.Credit
        ? checked(CreditsPosted - DebitsPosted - DebitsPending)
        : checked(DebitsPosted - CreditsPosted - CreditsPending);

    public bool IsEmpty(EntrySide normalSide) => Posted(normalSide) == 0 && DebitsPending == 0 && CreditsPending == 0;

    public void ApplyPosted(EntrySide side, long amount, DateTimeOffset now)
    {
        EnsurePositive(amount);
        if (side == EntrySide.Debit)
        {
            DebitsPosted = checked(DebitsPosted + amount);
        }
        else
        {
            CreditsPosted = checked(CreditsPosted + amount);
        }

        Touch(now);
    }

    public void ApplyPending(EntrySide side, long amount, DateTimeOffset now)
    {
        EnsurePositive(amount);
        if (side == EntrySide.Debit)
        {
            DebitsPending = checked(DebitsPending + amount);
        }
        else
        {
            CreditsPending = checked(CreditsPending + amount);
        }

        Touch(now);
    }

    public void ReleasePending(EntrySide side, long amount, DateTimeOffset now)
    {
        EnsurePositive(amount);
        long remaining = side == EntrySide.Debit ? checked(DebitsPending - amount) : checked(CreditsPending - amount);
        if (remaining < 0)
        {
            throw new InvalidOperationException($"Releasing {amount} would make the pending {side} total of account {AccountId} negative.");
        }

        if (side == EntrySide.Debit)
        {
            DebitsPending = remaining;
        }
        else
        {
            CreditsPending = remaining;
        }

        Touch(now);
    }

    public AccountBalanceDto ToDto(EntrySide normalSide)
    {
        Currency currency = Currency.FromCode(CurrencyCode);
        return new AccountBalanceDto(
            AccountId,
            currency,
            normalSide,
            Money.FromMinorUnits(DebitsPosted, currency),
            Money.FromMinorUnits(CreditsPosted, currency),
            Money.FromMinorUnits(DebitsPending, currency),
            Money.FromMinorUnits(CreditsPending, currency),
            Money.FromMinorUnits(Posted(normalSide), currency),
            Money.FromMinorUnits(Available(normalSide), currency),
            Version);
    }

    private static void EnsurePositive(long amount)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Ledger amounts must be positive.");
        }
    }

    private void Touch(DateTimeOffset now)
    {
        Version++;
        UpdatedAt = now;
    }
}
