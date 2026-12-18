using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Persistence;
using Rasch.Ledger.Application;
using Rasch.Ledger.Contracts;
using Rasch.Ledger.Persistence;

namespace Rasch.Ledger;

public static class LedgerModule
{
    public static IServiceCollection AddLedgerModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<LedgerDbContext>(LedgerDbContext.SchemaName);

        services.AddScoped<LedgerService>();
        services.AddScoped<ILedger>(sp => sp.GetRequiredService<LedgerService>());
        services.AddScoped<ILedgerReporting, LedgerReportingService>();

        services.AddHealthChecks()
            .AddDbContextCheck<LedgerDbContext>("ledger-database", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }

    /// <summary>Hold expiry and integrity monitoring. Register in exactly one host type (the worker).</summary>
    public static IServiceCollection AddLedgerBackgroundJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LedgerJobsOptions>()
            .Bind(configuration.GetSection(LedgerJobsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHostedService<PendingTransferExpiryService>();
        services.AddHostedService<LedgerIntegrityMonitorService>();
        return services;
    }
}
