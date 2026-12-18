namespace Rasch.Infrastructure.Messaging;

public sealed record OutboundMessage(Guid MessageId, string Type, string Payload, DateTimeOffset OccurredAt);

public interface IMessagePublisher
{
    /// <summary>Completes only after the broker has confirmed durable receipt; throws otherwise.</summary>
    Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken);
}
