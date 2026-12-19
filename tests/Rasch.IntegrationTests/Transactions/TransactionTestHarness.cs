using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Contracts;
using Rasch.Merchants.Application;
using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Application;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Persistence;
using Rasch.Transactions.Providers;
using Shouldly;

namespace Rasch.IntegrationTests.Transactions;

/// <summary>
/// Drives the transaction module through DI scopes, the way API requests and worker runs do. Every test uses its own
/// business, so balances never interfere; the processing engine is invoked explicitly instead of by the worker.
/// </summary>
internal sealed class TransactionTestHarness
{
    public const string SucceedingAccount = "0123456789";

    private readonly RaschApiFactory _factory;

    public TransactionTestHarness(RaschApiFactory factory)
    {
        _factory = factory;
        _ = factory.Server;
    }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Money Ngn(long minorUnits) => Money.FromMinorUnits(minorUnits, Currency.NGN);

    public SandboxPayoutProvider Sandbox => _factory.Services.GetRequiredService<SandboxPayoutProvider>();

    public async Task<Guid> CreateBusinessAsync(string country = "NG")
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        Result<BusinessDto> created = await scope.ServiceProvider.GetRequiredService<BusinessService>().CreateAsync(
            Guid.NewGuid(),
            new CreateBusinessRequest($"Txn Test {Guid.NewGuid():N}", null, BusinessType.LimitedCompany, country),
            Ct);
        return created.Value.Id;
    }

    public async Task<T> WithProcessorAsync<T>(Func<ITransactionProcessor, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ITransactionProcessor>());
    }

    public async Task<T> WithEngineAsync<T>(Func<TransactionEngine, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TransactionEngine>());
    }

    public async Task<T> WithPricingAsync<T>(Func<PricingAdministration, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<PricingAdministration>());
    }

    public async Task<T> WithDbAsync<T>(Func<TransactionsDbContext, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TransactionsDbContext>());
    }

    public Task<Result<TransactionDto>> TryCreditAsync(Guid businessId, long amount, string? providerReference = null) =>
        WithProcessorAsync(p => p.RecordInboundCreditAsync(
            new RecordInboundCreditCommand(businessId, SandboxPayoutProvider.ProviderName, providerReference ?? $"in_{Guid.NewGuid():N}", Ngn(amount)),
            Ct));

    public async Task<TransactionDto> CreditAsync(Guid businessId, long amount, string? providerReference = null)
    {
        Result<TransactionDto> result = await TryCreditAsync(businessId, amount, providerReference);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    /// <summary>Receives and settles a collection; returns the net amount now available to the merchant.</summary>
    public async Task<long> FundAsync(Guid businessId, long grossAmount)
    {
        TransactionDto credit = await CreditAsync(businessId, grossAmount);
        Result<TransactionDto> settled = await WithProcessorAsync(p => p.SettleCollectionAsync(credit.Id, Ct));
        settled.Value.Status.ShouldBe(TransactionStatus.Settled);
        return credit.Amount.MinorUnits - credit.Fee.MinorUnits;
    }

    public Task<Result<TransactionDto>> TryPayoutAsync(
        Guid businessId,
        long amount,
        string accountNumber = SucceedingAccount,
        string? idempotencyKey = null,
        string? reference = null,
        Currency? currency = null) =>
        WithProcessorAsync(p => p.InitiatePayoutAsync(
            new InitiatePayoutCommand(
                businessId,
                idempotencyKey ?? $"key-{Guid.NewGuid():N}",
                Money.FromMinorUnits(amount, currency ?? Currency.NGN),
                new PayoutDestination("058", accountNumber, "Ada Lovelace"),
                reference,
                "Test payout"),
            Ct));

    public async Task<TransactionDto> PayoutAsync(Guid businessId, long amount, string accountNumber = SucceedingAccount, string? idempotencyKey = null)
    {
        Result<TransactionDto> result = await TryPayoutAsync(businessId, amount, accountNumber, idempotencyKey);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    public Task<TransactionStatus?> ResumeAsync(Guid transactionId) => WithEngineAsync(e => e.ResumeAsync(transactionId, Ct));

    public async Task<TransactionDetailDto> DetailAsync(Guid transactionId)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<TransactionOperations>().GetDetailAsync(transactionId, Ct)).Value;
    }

    public Task<long> AvailableAsync(Guid businessId) =>
        BalanceAsync(LedgerAccountCodes.MerchantAvailable(businessId.ToString("N"), Currency.NGN));

    public Task<long> PendingAsync(Guid businessId) =>
        BalanceAsync(LedgerAccountCodes.MerchantPending(businessId.ToString("N"), Currency.NGN));

    public async Task AssertLedgerHealthyAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var reporting = scope.ServiceProvider.GetRequiredService<ILedgerReporting>();
        (await reporting.VerifyIntegrityAsync(Ct)).IsHealthy.ShouldBeTrue();
        (await reporting.GetTrialBalanceAsync(Currency.NGN, Ct)).IsBalanced.ShouldBeTrue();
    }

    public Task<int> CountAuditAsync(Guid transactionId, string action) =>
        WithDbAsync(db => db.AuditEntries.CountAsync(a => a.TargetId == transactionId.ToString() && a.Action == action, Ct));

    private async Task<long> BalanceAsync(string accountCode)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        Result<LedgerAccountDto> account = await ledger.GetAccountByCodeAsync(accountCode, Ct);
        if (account.IsFailure)
        {
            return 0;
        }

        return (await ledger.GetBalanceAsync(account.Value.Id, Ct)).Value.Available.MinorUnits;
    }
}
