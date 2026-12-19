using System.Net;
using System.Text.Json;
using Rasch.IntegrationTests.Infrastructure;
using Shouldly;

namespace Rasch.IntegrationTests.Api;

[Collection(ApiTestGroup.Name)]
public sealed class HealthEndpointTests
{
    private readonly RaschApiFactory _factory;

    public HealthEndpointTests(RaschApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Live_ReturnsHealthyWithoutCheckingDependencies()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.RootElement.GetProperty("checks").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Ready_ReportsPostgresRedisAndRabbitMqAsHealthy()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.RootElement.GetProperty("status").GetString().ShouldBe("Healthy");

        var checks = body.RootElement.GetProperty("checks").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("status").GetString());
        checks.Keys.ShouldBe(
            ["ledger-database", "identity-database", "merchants-database", "transactions-database", "redis", "rabbitmq"],
            ignoreOrder: true);
        checks.Values.ShouldAllBe(status => status == "Healthy");
    }
}
