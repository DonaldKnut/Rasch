using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Application;
using Rasch.Ledger.Contracts;
using Rasch.Ledger.Persistence;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Shouldly;

namespace Rasch.IntegrationTests.Ledger;

/// <summary>
/// Each call runs in its own DI scope (own DbContext and connection), the same way concurrent API requests would.
/// Every test creates its own uniquely-coded accounts, so tests never interfere through balances.
/// </summary>
internal sealed class LedgerTestHarness
{
    public static readonly Currency Ngn = Currency.FromCode("NGN");
    public static readonly Currency Usd = Currency.FromCode("USD");

    private readonly RaschApiFactory _factory;

    public LedgerTestHarness(RaschApiFactory factory)
    {
        _factory = factory;
        _ = factory.Server;
    }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string NewKey(string prefix = "test") => $"{prefix}:{Guid.NewGuid():N}";

    public static Money Ngn100(long minorUnits) => Money.FromMinorUnits(minorUnits, Ngn);

    public async Task<T> WithLedgerAsync<T>(Func<ILedger, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ILedger>());
    }

    public async Task<T> WithReportingAsync<T>(Func<ILedgerReporting, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ILedgerReporting>());
    }

    /// <summary>Runs against a <see cref="LedgerService"/> whose clock the test controls.</summary>
    public async Task<T> WithClockAsync<T>(TimeProvider clock, Func<LedgerService, Task<T>> action)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var service = new LedgerService(scope.ServiceProvider.GetRequiredService<LedgerDbContext>(), clock, NullLogger<LedgerService>.Instance);
        return await action(service);
    }

    public Task<LedgerAccountDto> OpenAsync(AccountType type, Currency? currency = null, bool allowNegativeBalance = false) =>
        WithLedgerAsync(async ledger => (await ledger.OpenAccountAsync(
            new OpenAccountRequest(
                $"test:{type.ToString().ToLowerInvariant()}:{Guid.NewGuid():N}",
                $"Test {type}",
                type,
                currency ?? Ngn,
                AllowNegativeBalance: allowNegativeBalance),
            Ct)).Value);

    /// <summary>A settlement bank (asset) and a merchant wallet (liability) credited with <paramref name="amount"/>.</summary>
    public async Task<(LedgerAccountDto Bank, LedgerAccountDto Merchant)> FundedMerchantAsync(long amount, Currency? currency = null)
    {
        LedgerAccountDto bank = await OpenAsync(AccountType.Asset, currency);
        LedgerAccountDto merchant = await OpenAsync(AccountType.Liability, currency);
        if (amount > 0)
        {
            (await TransferAsync(bank.Id, merchant.Id, amount, currency)).IsSuccess.ShouldBeTrue();
        }

        return (bank, merchant);
    }

    public Task<Result<LedgerTransactionDto>> TransferAsync(Guid debitAccountId, Guid creditAccountId, long amount, Currency? currency = null, string? idempotencyKey = null)
    {
        string key = idempotencyKey ?? NewKey();
        Money money = Money.FromMinorUnits(amount, currency ?? Ngn);
        return WithLedgerAsync(ledger => ledger.PostTransferAsync(
            new PostTransferRequest(key, key, "test.transfer", [new(debitAccountId, EntrySide.Debit, money), new(creditAccountId, EntrySide.Credit, money)]),
            Ct));
    }

    public Task<AccountBalanceDto> BalanceAsync(Guid accountId) =>
        WithLedgerAsync(async ledger => (await ledger.GetBalanceAsync(accountId, Ct)).Value);

    public async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var connection = new NpgsqlConnection(_factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        return connection;
    }

    public async Task<long> ScalarAsync(string sql, params object[] parameters)
    {
        await using NpgsqlConnection connection = await OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (object parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>A clock the test moves explicitly.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now;

    public ManualClock(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}
