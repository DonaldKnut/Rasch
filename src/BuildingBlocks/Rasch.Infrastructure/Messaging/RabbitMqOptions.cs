using System.ComponentModel.DataAnnotations;

namespace Rasch.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";
    public const string ConnectionStringName = "RabbitMq";

    [Required]
    public string ExchangeName { get; set; } = "rasch.events";

    /// <summary>
    /// Alternate exchange for messages no queue is bound to yet, so an event published before its consumer exists is parked rather than dropped.
    /// </summary>
    [Required]
    public string UnroutedExchangeName { get; set; } = "rasch.events.unrouted";

    [Required]
    public string UnroutedQueueName { get; set; } = "rasch.events.unrouted";
}
