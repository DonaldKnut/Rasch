using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rasch.Infrastructure.Messaging;
using Rasch.Infrastructure.Persistence;

namespace Rasch.Infrastructure.Outbox;

/// <summary>
/// Publishes one batch of pending outbox messages for a module. Rows are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c> so multiple worker instances can run concurrently without double-claiming.
/// </summary>
public sealed partial class OutboxProcessor<TContext>
    where TContext : ModuleDbContext
{
    private const int MaxBackoffExponent = 12;

    private readonly TContext _context;
    private readonly IMessagePublisher _publisher;
    private readonly TimeProvider _timeProvider;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxProcessor<TContext>> _logger;

    public OutboxProcessor(
        TContext context,
        IMessagePublisher publisher,
        TimeProvider timeProvider,
        IOptions<OutboxOptions> options,
        ILogger<OutboxProcessor<TContext>> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _context = context;
        _publisher = publisher;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    /// <returns>The number of messages claimed in this batch, whether or not they published successfully.</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        string schema = _context.Model.GetDefaultSchema()
            ?? throw new InvalidOperationException($"{typeof(TContext).Name} has no default schema.");

        await using IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        // The schema is a compile-time constant from the module's model, never user input.
#pragma warning disable EF1002
        List<OutboxMessage> messages = await _context.OutboxMessages
            .FromSqlRaw(
                $$"""
                SELECT * FROM "{{schema}}".outbox_messages
                WHERE processed_at IS NULL
                  AND attempts < {0}
                  AND (next_attempt_at IS NULL OR next_attempt_at <= {1})
                ORDER BY occurred_at
                LIMIT {2}
                FOR UPDATE SKIP LOCKED
                """,
                _options.MaxAttempts,
                now,
                _options.BatchSize)
            .ToListAsync(cancellationToken);
#pragma warning restore EF1002

        foreach (OutboxMessage message in messages)
        {
            try
            {
                await _publisher.PublishAsync(
                    new OutboundMessage(message.Id, message.Type, message.Payload, message.OccurredAt),
                    cancellationToken);
                message.MarkProcessed(_timeProvider.GetUtcNow());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                TimeSpan backoff = TimeSpan.FromSeconds(1L << Math.Min(message.Attempts + 1, MaxBackoffExponent));
                message.RecordFailure(ex.Message, _timeProvider.GetUtcNow().Add(backoff));

                if (message.Attempts >= _options.MaxAttempts)
                {
                    LogMessageAbandoned(message.Id, message.Type, message.Attempts, ex);
                }
                else
                {
                    LogPublishFailed(message.Id, message.Type, message.Attempts, ex);
                }
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish outbox message {MessageId} ({MessageType}) on attempt {Attempt}")]
    private partial void LogPublishFailed(Guid messageId, string messageType, int attempt, Exception exception);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Outbox message {MessageId} ({MessageType}) abandoned after {Attempt} attempts; manual intervention required")]
    private partial void LogMessageAbandoned(Guid messageId, string messageType, int attempt, Exception exception);
}
