using System.Collections.Frozen;
using Serilog.Core;
using Serilog.Events;

namespace Rasch.Infrastructure.Logging;

/// <summary>
/// Masks log properties whose names identify credentials, card data, PINs or personal identifiers,
/// including properties nested inside destructured objects, dictionaries and sequences.
/// This is a safety net: code must still never pass such values to a logger deliberately.
/// </summary>
public sealed class SensitiveDataEnricher : ILogEventEnricher
{
    public const string Mask = "***REDACTED***";

    private static readonly FrozenSet<string> SensitiveNames = new[]
    {
        "password", "passcode", "pin", "pinblock", "cvv", "cvv2", "cvc", "pan", "cardnumber", "track2",
        "accountnumber", "iban", "bvn", "nin", "otp", "authorization", "cookie", "setcookie",
        "apikey", "secret", "clientsecret", "token", "accesstoken", "refreshtoken", "idtoken",
        "privatekey", "signature", "mnemonic", "seedphrase", "connectionstring",
        "cardpin", "atmpin", "transactionpin", "newpin", "oldpin",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] SensitiveSuffixes = ["password", "secret", "token", "apikey", "privatekey"];

    private static readonly ScalarValue MaskValue = new(Mask);

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        foreach (KeyValuePair<string, LogEventPropertyValue> property in logEvent.Properties.ToList())
        {
            LogEventPropertyValue redacted = IsSensitive(property.Key) ? MaskValue : Redact(property.Value);
            if (!ReferenceEquals(redacted, property.Value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, redacted));
            }
        }
    }

    internal static bool IsSensitive(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        string normalized = Normalize(name);
        if (SensitiveNames.Contains(normalized))
        {
            return true;
        }

        return SensitiveSuffixes.Any(suffix => normalized.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static string Normalize(string name)
    {
        Span<char> buffer = stackalloc char[Math.Min(name.Length, 128)];
        int length = 0;
        foreach (char c in name)
        {
            if (length == buffer.Length)
            {
                break;
            }

            if (char.IsLetterOrDigit(c))
            {
                buffer[length++] = char.ToLowerInvariant(c);
            }
        }

        return new string(buffer[..length]);
    }

    private static LogEventPropertyValue Redact(LogEventPropertyValue value)
    {
        switch (value)
        {
            case StructureValue structure:
            {
                bool changed = false;
                var properties = new List<LogEventProperty>(structure.Properties.Count);
                foreach (LogEventProperty property in structure.Properties)
                {
                    LogEventPropertyValue redacted = IsSensitive(property.Name) ? MaskValue : Redact(property.Value);
                    changed |= !ReferenceEquals(redacted, property.Value);
                    properties.Add(ReferenceEquals(redacted, property.Value) ? property : new LogEventProperty(property.Name, redacted));
                }

                return changed ? new StructureValue(properties, structure.TypeTag) : value;
            }

            case DictionaryValue dictionary:
            {
                bool changed = false;
                var elements = new List<KeyValuePair<ScalarValue, LogEventPropertyValue>>(dictionary.Elements.Count);
                foreach (KeyValuePair<ScalarValue, LogEventPropertyValue> element in dictionary.Elements)
                {
                    LogEventPropertyValue redacted = IsSensitive(element.Key.Value?.ToString()) ? MaskValue : Redact(element.Value);
                    changed |= !ReferenceEquals(redacted, element.Value);
                    elements.Add(new KeyValuePair<ScalarValue, LogEventPropertyValue>(element.Key, redacted));
                }

                return changed ? new DictionaryValue(elements) : value;
            }

            case SequenceValue sequence:
            {
                bool changed = false;
                var elements = new List<LogEventPropertyValue>(sequence.Elements.Count);
                foreach (LogEventPropertyValue element in sequence.Elements)
                {
                    LogEventPropertyValue redacted = Redact(element);
                    changed |= !ReferenceEquals(redacted, element);
                    elements.Add(redacted);
                }

                return changed ? new SequenceValue(elements) : value;
            }

            default:
                return value;
        }
    }
}
