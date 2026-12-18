using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Persistence;
using Rasch.Merchants.Application;
using Rasch.Merchants.Contracts;
using Rasch.Merchants.Persistence;
using Rasch.Merchants.Verification;

namespace Rasch.Merchants;

public static class MerchantsModule
{
    public static IServiceCollection AddMerchantsModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<MerchantsDbContext>(MerchantsDbContext.SchemaName);

        services.AddScoped<BusinessService>();
        services.AddScoped<MembershipService>();
        services.AddScoped<KybService>();
        services.AddScoped<IBusinessDirectory, BusinessDirectory>();
        services.AddScoped<IAuthorizationHandler, BusinessPermissionHandler>();

        // Only the sandbox provider exists; a licensed registry/tax data provider must be contracted before production.
        services.AddSingleton<IKybVerificationProvider, SandboxKybVerificationProvider>();

        services.AddHealthChecks()
            .AddDbContextCheck<MerchantsDbContext>("merchants-database", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }
}
