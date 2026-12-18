using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rasch.Infrastructure.Outbox;

namespace Rasch.Infrastructure.Persistence;

public static class PersistenceExtensions
{
    public const string PostgresConnectionStringName = "Postgres";

    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : ModuleDbContext
    {
        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            string connectionString = serviceProvider
                .GetRequiredService<IConfiguration>()
                .GetRequiredConnectionString(PostgresConnectionStringName);

            ConfigureModuleDbContext<TContext>(options, connectionString, schema);
            options.AddInterceptors(serviceProvider.GetRequiredService<DomainEventsToOutboxInterceptor>());
        });

        services.AddScoped<OutboxProcessor<TContext>>();
        return services;
    }

    /// <summary>
    /// Shared by runtime registration and design-time factories so migrations are generated against the exact runtime model.
    /// Connection-level retries are deliberately not enabled: financial operations use explicit transactions
    /// and must never be replayed implicitly by the provider.
    /// </summary>
    public static DbContextOptionsBuilder ConfigureModuleDbContext<TContext>(
        DbContextOptionsBuilder options,
        string connectionString,
        string schema)
        where TContext : ModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(options);

        return options
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__ef_migrations_history", schema);
                npgsql.MigrationsAssembly(typeof(TContext).Assembly.GetName().Name);
            })
            .UseSnakeCaseNamingConvention();
    }

    public static async Task MigrateModuleDatabaseAsync<TContext>(this IServiceProvider services, CancellationToken cancellationToken = default)
        where TContext : ModuleDbContext
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        TContext context = scope.ServiceProvider.GetRequiredService<TContext>();
        await context.Database.MigrateAsync(cancellationToken);
    }
}
