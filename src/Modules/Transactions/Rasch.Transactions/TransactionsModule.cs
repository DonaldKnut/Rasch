using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Persistence;
using Rasch.Transactions.Application;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Persistence;
using Rasch.Transactions.Providers;

namespace Rasch.Transactions;

public static class TransactionsModule
{
    /// <summary>Everything the API host needs: initiation, provider reports, operations views and pricing.</summary>
    public static IServiceCollection AddTransactionsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransactionsCore(configuration);

        services.AddScoped<FeeService>();
        services.AddScoped<PricingAdministration>();
        services.AddScoped<TransactionOperations>();
        services.AddScoped<ITransactionProcessor, TransactionProcessor>();

        services.AddHealthChecks()
            .AddDbContextCheck<TransactionsDbContext>("transactions-database", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }

    /// <summary>The background engine that sends payouts, inquires about unknown outcomes and recovers interrupted steps.</summary>
    public static IServiceCollection AddTransactionProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransactionsCore(configuration);
        services.AddHostedService<TransactionProcessingService>();
        return services;
    }

    private static void AddTransactionsCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TransactionsDbContext>(TransactionsDbContext.SchemaName);

        services.AddOptions<TransactionsOptions>()
            .Bind(configuration.GetSection(TransactionsOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.Processing.LeaseDuration > o.ProviderCallTimeout, "Transactions:Processing:LeaseDuration must exceed ProviderCallTimeout.")
            .ValidateOnStart();

        services.AddScoped<TransactionLedger>();
        services.AddScoped<TransactionEngine>();
        services.AddSingleton<PayoutProviderRegistry>();

        // Real providers are added in Phase 6; until then only the sandbox exists and production refuses it.
        services.AddSingleton<SandboxPayoutProvider>();
        services.AddSingleton<IPayoutProvider>(sp => sp.GetRequiredService<SandboxPayoutProvider>());
    }
}
