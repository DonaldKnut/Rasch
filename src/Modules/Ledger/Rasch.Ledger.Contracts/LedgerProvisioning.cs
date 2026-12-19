using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Contracts;

public static class LedgerProvisioning
{
    /// <summary>
    /// Opens the account, or returns the existing one with the same code. Safe to call repeatedly and concurrently.
    /// Fails if an account with that code exists but differs in type, currency or owner: account codes identify
    /// exactly one purpose, so a mismatch means a caller bug and must never be silently accepted.
    /// </summary>
    public static async Task<Result<LedgerAccountDto>> EnsureAccountAsync(this ILedger ledger, OpenAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(request);

        Result<LedgerAccountDto> opened = await ledger.OpenAccountAsync(request, cancellationToken);
        if (opened.IsSuccess || opened.Error!.Code != LedgerErrorCodes.AccountCodeTaken)
        {
            return opened;
        }

        Result<LedgerAccountDto> existing = await ledger.GetAccountByCodeAsync(request.Code, cancellationToken);
        if (existing.IsFailure)
        {
            return existing;
        }

        LedgerAccountDto account = existing.Value;
        bool matches = account.Type == request.Type
            && account.Currency.Equals(request.Currency)
            && account.OwnerType == request.OwnerType
            && account.OwnerId == request.OwnerId
            && account.AllowNegativeBalance == request.AllowNegativeBalance;

        return matches
            ? existing
            : Result.Failure<LedgerAccountDto>(LedgerErrors.AccountCodeTaken(request.Code));
    }
}
