using Rasch.Ledger.Contracts;
using Rasch.Ledger.Domain;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Application;

/// <summary>
/// Accounts whose balance rows are locked (<c>FOR UPDATE</c>) by the current database transaction.
/// All balance changes and overdraft decisions happen against this locked state.
/// </summary>
internal sealed class LockedAccounts
{
    private readonly Dictionary<Guid, LedgerAccount> _accounts;
    private readonly Dictionary<Guid, AccountBalance> _balances;
    private Dictionary<Guid, long>? _availableBefore;

    public LockedAccounts(IEnumerable<LedgerAccount> accounts, IEnumerable<AccountBalance> balances)
    {
        _accounts = accounts.ToDictionary(a => a.Id);
        _balances = balances.ToDictionary(b => b.AccountId);
    }

    public IReadOnlyCollection<LedgerAccount> Accounts => _accounts.Values;

    public LedgerAccount Account(Guid accountId) => _accounts[accountId];

    public AccountBalance Balance(Guid accountId) => _balances[accountId];

    /// <param name="isCorrection">Reversals may touch frozen accounts so erroneous or fraudulent credits can be removed.</param>
    public Error? CheckCanPost(Guid accountId, string currencyCode, bool isCorrection = false)
    {
        LedgerAccount account = _accounts[accountId];

        bool statusAllowed = account.Status == AccountStatus.Active
            || (isCorrection && account.Status == AccountStatus.Frozen);
        if (!statusAllowed)
        {
            return LedgerErrors.AccountNotActive(accountId, account.Status);
        }

        return string.Equals(account.CurrencyCode, currencyCode, StringComparison.Ordinal)
            ? null
            : LedgerErrors.CurrencyMismatch(accountId, account.CurrencyCode, currencyCode);
    }

    /// <summary>Records available balances before any change so overdrafts can be detected afterwards.</summary>
    public void CaptureAvailableBalances() =>
        _availableBefore = _accounts.Values.ToDictionary(a => a.Id, a => _balances[a.Id].Available(a.NormalSide));

    /// <summary>
    /// An account that does not allow negative balances may not end below zero if this operation reduced its available balance.
    /// Accounts that were already negative may still receive funds.
    /// </summary>
    public Error? FindOverdraft()
    {
        if (_availableBefore is null)
        {
            throw new InvalidOperationException("Available balances must be captured before changes are applied.");
        }

        foreach (LedgerAccount account in _accounts.Values.OrderBy(a => a.Id))
        {
            long after = _balances[account.Id].Available(account.NormalSide);
            if (!account.AllowNegativeBalance && after < 0 && after < _availableBefore[account.Id])
            {
                return LedgerErrors.InsufficientFunds(account.Id);
            }
        }

        return null;
    }
}
