using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rasch.Identity.Application;
using Rasch.Identity.Authentication;
using Rasch.Identity.Contracts;
using Rasch.Identity.Persistence;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Persistence;
using Rasch.Infrastructure.Security;

namespace Rasch.Identity;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<IdentityDbContext>(IdentityDbContext.SchemaName);

        services.AddOptions<RaschIdentityOptions>()
            .Bind(configuration.GetSection(RaschIdentityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddDataProtection()
            .SetApplicationName("Rasch")
            .PersistKeysToDbContext<IdentityDbContext>();

        services.AddScoped<AuthService>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<PlatformRoleService>();
        services.AddScoped<IUserDirectory, UserDirectory>();

        services.AddAuthentication(RaschAuthentication.Scheme)
            .AddScheme<AuthenticationSchemeOptions, RaschAuthenticationHandler>(RaschAuthentication.Scheme, _ => { });
        services.AddAuthorization();
        services.AddSingleton<IAuthorizationHandler, PlatformPermissionHandler>();

        services.AddHealthChecks()
            .AddDbContextCheck<IdentityDbContext>("identity-database", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }
}
