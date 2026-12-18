using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace Rasch.Infrastructure.Email;

/// <summary>
/// Message bodies may contain one-time tokens. Implementations must never log the body.
/// </summary>
public sealed record EmailMessage(string To, string Subject, string Body, string Category);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Development only: write messages as .eml files here instead of sending them.</summary>
    public string? PickupDirectory { get; set; }
}

/// <summary>Development transport: drops RFC 822 files into a local folder for inspection.</summary>
internal sealed class PickupDirectoryEmailSender : IEmailSender
{
    private readonly string _directory;
    private readonly TimeProvider _timeProvider;

    public PickupDirectoryEmailSender(IOptions<EmailOptions> options, TimeProvider timeProvider)
    {
        _directory = options.Value.PickupDirectory ?? throw new InvalidOperationException("Email:PickupDirectory is not configured.");
        _timeProvider = timeProvider;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        Directory.CreateDirectory(_directory);

        string content = string.Create(CultureInfo.InvariantCulture, $"""
            Date: {_timeProvider.GetUtcNow():R}
            To: {message.To}
            Subject: {message.Subject}
            X-Rasch-Category: {message.Category}
            Content-Type: text/plain; charset=utf-8

            {message.Body}
            """);

        string path = Path.Combine(_directory, $"{_timeProvider.GetUtcNow():yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await File.WriteAllTextAsync(path, content, Encoding.UTF8, cancellationToken);
    }
}

/// <summary>Used when no transport is configured: fails loudly rather than silently dropping security emails.</summary>
internal sealed class UnconfiguredEmailSender : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No email transport is configured. Configure a provider before enabling user registration.");
}
