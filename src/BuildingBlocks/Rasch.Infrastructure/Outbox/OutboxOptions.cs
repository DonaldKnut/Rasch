using System.ComponentModel.DataAnnotations;

namespace Rasch.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    [Range(typeof(TimeSpan), "00:00:00.100", "00:10:00")]
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(2);

    [Range(1, 1000)]
    public int BatchSize { get; set; } = 100;

    /// <summary>Messages that reach this many failed attempts stop being retried and require operator attention.</summary>
    [Range(1, 100)]
    public int MaxAttempts { get; set; } = 20;
}
