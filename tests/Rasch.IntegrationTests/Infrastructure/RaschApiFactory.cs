using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rasch.Infrastructure.Email;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace Rasch.IntegrationTests.Infrastructure;

/// <summary>
/// Boots the real API against disposable PostgreSQL, Redis and RabbitMQ containers. Requires a running Docker daemon.
/// </summary>
public sealed class RaschApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string BootstrapAdminEmail = "root-admin@rasch.test";

    public const int TransactionInquiriesBeforeAttention = 3;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management-alpine").Build();

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqConnectionString => _rabbitMq.GetConnectionString();

    /// <summary>Every email the API sends, shared by all hosts derived from this factory.</summary>
    public CapturingEmailSender Emails { get; } = new();

    internal SemaphoreSlim StaffLock { get; } = new(1, 1);

    internal TestUser? PlatformAdmin { get; set; }

    internal TestUser? ComplianceOfficer { get; set; }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync(), _rabbitMq.StartAsync());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        StaffLock.Dispose();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:Redis", _redis.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _rabbitMq.GetConnectionString());
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "true");
        builder.UseSetting("RateLimiting:PermitsPerWindow", "100000");
        builder.UseSetting("RateLimiting:AuthPermitsPerWindow", "100000");
        builder.UseSetting("Identity:BootstrapPlatformAdminEmail", BootstrapAdminEmail);

        // Recovery paths are driven explicitly by tests, so inquiries are due immediately and escalate quickly.
        builder.UseSetting("Transactions:InitialInquiryDelay", "00:00:00");
        builder.UseSetting("Transactions:MaxInquiryDelay", "00:00:00");
        builder.UseSetting("Transactions:InquiriesBeforeAttention", TransactionInquiriesBeforeAttention.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }
}

[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<RaschApiFactory>
{
    public const string Name = "Rasch API with real dependencies";
}
