using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Email;
using Rasch.Infrastructure.Security;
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

        services.AddOptions<PlatformOptions>()
            .Bind(configuration.GetSection(PlatformOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.AddScoped<IRequestContext, HttpRequestContext>();
        services.AddSingleton<IAuthorizationHandler, MfaCompletedHandler>();
        services.AddSingleton<IAuthorizationHandler, UserPrincipalHandler>();

        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{EmailOptions.SectionName}:{nameof(EmailOptions.PickupDirectory)}"]))
        {
            services.TryAddSingleton<IEmailSender, PickupDirectoryEmailSender>();
        }
        else
        {
            services.TryAddSingleton<IEmailSender, UnconfiguredEmailSender>();
        }

        services.AddSingleton<RabbitMqConnectionProvider>();
        services.AddSingleton<IMessagePublisher, RabbitMqMessagePublisher>();
        services.AddSingleton<DomainEventsToOutboxInterceptor>();

        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", tags: [HealthEndpoints.ReadyTag])
            .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [HealthEndpoints.ReadyTag]);

        return services;
    }
}
