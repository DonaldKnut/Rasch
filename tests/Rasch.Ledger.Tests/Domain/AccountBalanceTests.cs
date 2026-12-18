using Rasch.Ledger.Contracts;
using Rasch.Ledger.Domain;
using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.Ledger.Tests.Domain;

public sealed class AccountBalanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreditNormalAccount_AvailableExcludesOutgoingHoldsButNotIncomingHolds()
    {
        AccountBalance balance = NewBalance(AccountType.Liability);

        balance.ApplyPosted(EntrySide.Credit, 10_000, Now);
        balance.ApplyPending(EntrySide.Debit, 3_000, Now);
        balance.ApplyPending(EntrySide.Credit, 5_000, Now);

        balance.Posted(EntrySide.Credit).ShouldBe(10_000);
        balance.Available(EntrySide.Credit).ShouldBe(7_000);
    }

    [Fact]
    public void DebitNormalAccount_AvailableExcludesOutgoingHolds()
    {
        AccountBalance balance = NewBalance(AccountType.Asset);

        balance.ApplyPosted(EntrySide.Debit, 10_000, Now);
        balance.ApplyPosted(EntrySide.Credit, 1_000, Now);
        balance.ApplyPending(EntrySide.Credit, 2_000, Now);

        balance.Posted(EntrySide.Debit).ShouldBe(9_000);
        balance.Available(EntrySide.Debit).ShouldBe(7_000);
    }

    [Fact]
    public void EveryChange_IncrementsVersion()
    {
        AccountBalance balance = NewBalance(AccountType.Liability);

        balance.ApplyPosted(EntrySide.Credit, 1, Now);
        balance.ApplyPending(EntrySide.Debit, 1, Now);
        balance.ReleasePending(EntrySide.Debit, 1, Now);

        balance.Version.ShouldBe(3);
    }

    [Fact]
    public void ReleasePending_CannotReleaseMoreThanHeld()
    {
        AccountBalance balance = NewBalance(AccountType.Liability);
        balance.ApplyPending(EntrySide.Debit, 100, Now);

        Should.Throw<InvalidOperationException>(() => balance.ReleasePending(EntrySide.Debit, 101, Now));
        balance.DebitsPending.ShouldBe(100);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Changes_RejectNonPositiveAmounts(long amount)
    {
        AccountBalance balance = NewBalance(AccountType.Liability);

        Should.Throw<ArgumentOutOfRangeException>(() => balance.ApplyPosted(EntrySide.Credit, amount, Now));
        Should.Throw<ArgumentOutOfRangeException>(() => balance.ApplyPending(EntrySide.Credit, amount, Now));
    }

    [Fact]
    public void ApplyPosted_ThrowsOnOverflowInsteadOfWrapping()
    {
        AccountBalance balance = NewBalance(AccountType.Liability);
        balance.ApplyPosted(EntrySide.Credit, long.MaxValue, Now);

        Should.Throw<OverflowException>(() => balance.ApplyPosted(EntrySide.Credit, 1, Now));
    }

    [Fact]
    public void IsEmpty_RequiresZeroPostedAndNoHolds()
    {
        AccountBalance balance = NewBalance(AccountType.Liability);
        balance.IsEmpty(EntrySide.Credit).ShouldBeTrue();

        balance.ApplyPosted(EntrySide.Credit, 500, Now);
        balance.ApplyPosted(EntrySide.Debit, 500, Now);
        balance.IsEmpty(EntrySide.Credit).ShouldBeTrue();

        balance.ApplyPending(EntrySide.Credit, 1, Now);
        balance.IsEmpty(EntrySide.Credit).ShouldBeFalse();
    }

    [Fact]
    public void Close_RejectsAccountWithBalance()
    {
        LedgerAccount account = NewAccount(AccountType.Liability);
        AccountBalance balance = AccountBalance.OpenFor(account, Now);
        balance.ApplyPosted(EntrySide.Credit, 1, Now);

        account.Close(balance, "merchant offboarded", Now).Error!.Code.ShouldBe(LedgerErrorCodes.AccountNotEmpty);
        account.Status.ShouldBe(AccountStatus.Active);
    }

    [Fact]
    public void OpenAccount_RejectsInvalidCode()
    {
        var request = new OpenAccountRequest("Liability:Merchant 1", "Bad", AccountType.Liability, Currency.FromCode("NGN"));
        LedgerAccount.Open(Guid.CreateVersion7(), request, Now).Error!.Code.ShouldBe(LedgerErrorCodes.InvalidRequest);
    }

    [Fact]
    public void OpenAccount_DerivesNormalSideFromType()
    {
        NewAccount(AccountType.Asset).NormalSide.ShouldBe(EntrySide.Debit);
        NewAccount(AccountType.Expense).NormalSide.ShouldBe(EntrySide.Debit);
        NewAccount(AccountType.Liability).NormalSide.ShouldBe(EntrySide.Credit);
        NewAccount(AccountType.Equity).NormalSide.ShouldBe(EntrySide.Credit);
        NewAccount(AccountType.Revenue).NormalSide.ShouldBe(EntrySide.Credit);
    }

    private static AccountBalance NewBalance(AccountType type) => AccountBalance.OpenFor(NewAccount(type), Now);

    private static LedgerAccount NewAccount(AccountType type)
    {
        var request = new OpenAccountRequest($"test:{type.ToString().ToLowerInvariant()}", "Test", type, Currency.FromCode("NGN"));
        return LedgerAccount.Open(Guid.CreateVersion7(), request, Now).Value;
    }
}
