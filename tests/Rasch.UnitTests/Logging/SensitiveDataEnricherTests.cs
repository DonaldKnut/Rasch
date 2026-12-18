using Rasch.Infrastructure.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Shouldly;

namespace Rasch.UnitTests.Logging;

public sealed class SensitiveDataEnricherTests
{
    [Theory]
    [InlineData("Password")]
    [InlineData("new_password")]
    [InlineData("api-key")]
    [InlineData("WebhookSecret")]
    [InlineData("AccessToken")]
    [InlineData("CardNumber")]
    [InlineData("cvv")]
    [InlineData("TransactionPin")]
    [InlineData("BVN")]
    [InlineData("Authorization")]
    public void IsSensitive_DetectsSensitiveNames(string name)
    {
        SensitiveDataEnricher.IsSensitive(name).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Amount")]
    [InlineData("Currency")]
    [InlineData("Company")]
    [InlineData("Shipping")]
    [InlineData("Reference")]
    public void IsSensitive_LeavesOrdinaryNamesAlone(string name)
    {
        SensitiveDataEnricher.IsSensitive(name).ShouldBeFalse();
    }

    [Fact]
    public void Enrich_MasksTopLevelAndNestedSensitiveValues()
    {
        var sink = new CollectingSink();
        using Logger logger = new LoggerConfiguration()
            .Enrich.With<SensitiveDataEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        var request = new
        {
            Reference = "TXN-001",
            CardNumber = "4111111111111111",
            Customer = new { Name = "Ada", Bvn = "22222222222" },
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer abc.def.ghi", ["Accept"] = "application/json" },
        };

        logger.Information("Login attempt with {Password} for {@Request}", "hunter2", request);

        string rendered = sink.Events.Single().RenderMessage(System.Globalization.CultureInfo.InvariantCulture);
        rendered.ShouldNotContain("hunter2");
        rendered.ShouldNotContain("4111111111111111");
        rendered.ShouldNotContain("22222222222");
        rendered.ShouldNotContain("abc.def.ghi");
        rendered.ShouldContain("TXN-001");
        rendered.ShouldContain("Ada");
        rendered.ShouldContain("application/json");
        rendered.ShouldContain(SensitiveDataEnricher.Mask);
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
