using System.Text.RegularExpressions;
using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Domain;

internal sealed partial class LedgerAccount : AggregateRoot<Guid>
{
    public const int MaxCodeLength = 200;
    public const int MaxNameLength = 200;
    public const int MaxOwnerLength = 100;

    private LedgerAccount()
        : base(Guid.Empty)
    {
        Code = string.Empty;
        Name = string.Empty;
        CurrencyCode = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public AccountType Type { get; private set; }

    public EntrySide NormalSide { get; private set; }

    public string CurrencyCode { get; private set; }

    public AccountStatus Status { get; private set; }

    public string? OwnerType { get; private set; }

    public string? OwnerId { get; private set; }

    public bool AllowNegativeBalance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Currency Currency => Currency.FromCode(CurrencyCode);

    public static Result<LedgerAccount> Open(Guid id, OpenAccountRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > MaxCodeLength || !CodePattern().IsMatch(request.Code))
        {
            return Result.Failure<LedgerAccount>(LedgerErrors.InvalidRequest(
                "Account code must be lower-case segments of [a-z0-9] separated by ':', '.', '_' or '-', at most 200 characters."));
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > MaxNameLength)
        {
            return Result.Failure<LedgerAccount>(LedgerErrors.InvalidRequest("Account name is required and must be at most 200 characters."));
        }

        if (!Enum.IsDefined(request.Type))
        {
            return Result.Failure<LedgerAccount>(LedgerErrors.InvalidRequest("Account type is not valid."));
        }

        if (request.Currency is null)
        {
            return Result.Failure<LedgerAccount>(LedgerErrors.InvalidRequest("Currency is required."));
        }

        if (request.OwnerType?.Length > MaxOwnerLength || request.OwnerId?.Length > MaxOwnerLength)
        {
            return Result.Failure<LedgerAccount>(LedgerErrors.InvalidRequest("Owner type and owner id must be at most 100 characters."));
        }

        var account = new LedgerAccount
        {
            Id = id,
            Code = request.Code,
            Name = request.Name.Trim(),
            Type = request.Type,
            NormalSide = request.Type.NormalSide(),
            CurrencyCode = request.Currency.Code,
            Status = AccountStatus.Active,
            OwnerType = request.OwnerType,
            OwnerId = request.OwnerId,
            AllowNegativeBalance = request.AllowNegativeBalance,
            CreatedAt = now,
            UpdatedAt = now,
        };

        account.Raise(new LedgerAccountOpened(id, account.Code, account.CurrencyCode, account.Type, now));
        return Result.Success(account);
    }

    public Result Freeze(string reason, DateTimeOffset now) =>
        Status == AccountStatus.Active
            ? ChangeStatus(AccountStatus.Frozen, reason, now)
            : Result.Failure(LedgerErrors.AccountNotActive(Id, Status));

    public Result Unfreeze(string reason, DateTimeOffset now) =>
        Status == AccountStatus.Frozen
            ? ChangeStatus(AccountStatus.Active, reason, now)
            : Result.Failure(LedgerErrors.InvalidRequest($"Ledger account {Id} is {Status}, not Frozen."));

    public Result Close(AccountBalance balance, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(balance);

        if (Status == AccountStatus.Closed)
        {
            return Result.Failure(LedgerErrors.AccountNotActive(Id, Status));
        }

        return balance.IsEmpty(NormalSide)
            ? ChangeStatus(AccountStatus.Closed, reason, now)
            : Result.Failure(LedgerErrors.AccountNotEmpty(Id));
    }

    public LedgerAccountDto ToDto() =>
        new(Id, Code, Name, Type, NormalSide, Currency, Status, OwnerType, OwnerId, AllowNegativeBalance, CreatedAt);

    private Result ChangeStatus(AccountStatus status, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(LedgerErrors.InvalidRequest("A reason is required to change account status."));
        }

        Status = status;
        UpdatedAt = now;
        Raise(new LedgerAccountStatusChanged(Id, status, reason, now));
        return Result.Success();
    }

    [GeneratedRegex("^[a-z0-9]+(?:[:._-][a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
