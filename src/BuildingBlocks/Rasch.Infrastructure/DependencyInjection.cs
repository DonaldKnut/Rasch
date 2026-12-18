using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Messaging;
using Rasch.Infrastructure.Outbox;
using StackExchange.Redis;

namespace Rasch.Infrastructure;

public static class DependencyInjection
{
    public const string RedisConnectionStringName = "Redis";

    /// <summary>
    /// Registers cross-cutting infrastructure shared by every host. Redis is registered for caching, rate limiting
    /// and coordination only; it must never hold authoritative financial state.
    /// </summary>
    public static IServiceCollection AddRaschInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            ConfigurationOptions redisOptions = ConfigurationOptions.Parse(
                configuration.GetRequiredConnectionString(RedisConnectionStringName));
            redisOptions.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(redisOptions);
        });

        services.AddSingleton<RabbitMqConnectionProvider>();
        services.AddSingleton<IMessagePublisher, RabbitMqMessagePublisher>();
        services.AddSingleton<DomainEventsToOutboxInterceptor>();

        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", tags: [HealthEndpoints.ReadyTag])
            .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }
}
