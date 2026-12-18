using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rasch.Infrastructure.Email;

namespace Rasch.IntegrationTests.Infrastructure;

public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public IReadOnlyList<EmailMessage> Sent => [.. _sent];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string email, string category) =>
        _sent.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase) && m.Category == category).ToList();

    /// <summary>The <c>token</c> query value from the most recent link of <paramref name="category"/> sent to <paramref name="email"/>.</summary>
    public string LatestToken(string email, string category)
    {
        IReadOnlyList<EmailMessage> messages = To(email, category);
        EmailMessage message = messages.Count > 0
            ? messages[^1]
            : throw new InvalidOperationException($"No '{category}' email was sent to {email}.");
        Match match = TokenPattern().Match(message.Body);
        return match.Success
            ? Uri.UnescapeDataString(match.Groups[1].Value)
            : throw new InvalidOperationException($"The '{category}' email to {email} contains no token.");
    }

    [GeneratedRegex(@"token=([A-Za-z0-9_\-%]+)")]
    private static partial Regex TokenPattern();
}
