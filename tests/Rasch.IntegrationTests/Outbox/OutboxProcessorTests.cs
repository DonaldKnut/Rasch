using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Rasch.Infrastructure.Messaging;
using Rasch.Infrastructure.Outbox;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Persistence;
using Shouldly;

namespace Rasch.IntegrationTests.Outbox;

[Collection(ApiTestGroup.Name)]
public sealed class OutboxProcessorTests
{
    private readonly RaschApiFactory _factory;

    public OutboxProcessorTests(RaschApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ProcessBatch_PublishesToBrokerWithConfirmAndMarksMessageProcessed()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        _ = _factory.Server;
        Guid messageId = Guid.CreateVersion7();

        await using (AsyncServiceScope scope = _factory.Services.CreateAsyncScope())
        {
            LedgerDbContext context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
            context.OutboxMessages.Add(OutboxMessage.Create(messageId, "Rasch.Tests.SomethingHappened", """{"value":42}""", DateTimeOffset.UtcNow));
            await context.SaveChangesAsync(cancellationToken);

            // Other tests leave ledger events in the same outbox, so keep draining until this message is handled.
            OutboxProcessor<LedgerDbContext> processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor<LedgerDbContext>>();
            for (int batch = 0; batch < 100 && (await LoadAsync(messageId, cancellationToken)).ProcessedAt is null; batch++)
            {
                await processor.ProcessBatchAsync(cancellationToken);
            }
        }

        OutboxMessage stored = await LoadAsync(messageId, cancellationToken);
        stored.ProcessedAt.ShouldNotBeNull();
        stored.Attempts.ShouldBe(1);
        stored.LastError.ShouldBeNull();

        (await DrainUnroutedMessageIdsAsync(cancellationToken)).ShouldContain(messageId.ToString());
    }

    [Fact]
    public async Task ProcessBatch_WhenPublishFails_KeepsMessagePendingWithBackoff()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        _ = _factory.Server;
        Guid messageId = Guid.CreateVersion7();

        await using (AsyncServiceScope scope = _factory.Services.CreateAsyncScope())
        {
            LedgerDbContext context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
            context.OutboxMessages.Add(OutboxMessage.Create(messageId, "Rasch.Tests.WillFail", """{"value":1}""", DateTimeOffset.UtcNow.AddYears(-1)));
            await context.SaveChangesAsync(cancellationToken);

            var processor = new OutboxProcessor<LedgerDbContext>(
                context,
                new FailingPublisher(),
                TimeProvider.System,
                Options.Create(new OutboxOptions()),
                NullLogger<OutboxProcessor<LedgerDbContext>>.Instance);
            await processor.ProcessBatchAsync(cancellationToken);
        }

        OutboxMessage stored = await LoadAsync(messageId, cancellationToken);
        stored.ProcessedAt.ShouldBeNull();
        stored.Attempts.ShouldBe(1);
        stored.LastError.ShouldBe("broker unavailable");
        stored.NextAttemptAt.ShouldNotBeNull();
        stored.NextAttemptAt.Value.ShouldBeGreaterThan(DateTimeOffset.UtcNow);
    }

    private async Task<OutboxMessage> LoadAsync(Guid messageId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        LedgerDbContext context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        return await context.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == messageId, cancellationToken);
    }

    private async Task<List<string>> DrainUnroutedMessageIdsAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory { Uri = new Uri(_factory.RabbitMqConnectionString) };
        await using IConnection connection = await factory.CreateConnectionAsync(cancellationToken);
        await using IChannel channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        var ids = new List<string>();
        while (await channel.BasicGetAsync(new RabbitMqOptions().UnroutedQueueName, autoAck: true, cancellationToken) is { } delivery)
        {
            ids.Add(delivery.BasicProperties.MessageId ?? string.Empty);
        }

        return ids;
    }

    private sealed class FailingPublisher : IMessagePublisher
    {
        public Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("broker unavailable");
    }
}
