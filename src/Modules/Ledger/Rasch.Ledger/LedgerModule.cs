using Microsoft.Extensions.DependencyInjection;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Persistence;
using Rasch.Ledger.Persistence;

namespace Rasch.Ledger;

public static class LedgerModule
{
    public static IServiceCollection AddLedgerModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<LedgerDbContext>(LedgerDbContext.SchemaName);

        services.AddHealthChecks()
            .AddDbContextCheck<LedgerDbContext>("ledger-database", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }
}
