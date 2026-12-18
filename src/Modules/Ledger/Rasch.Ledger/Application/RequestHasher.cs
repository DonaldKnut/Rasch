using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rasch.Ledger.Contracts;

namespace Rasch.Ledger.Application;

/// <summary>
/// Produces a stable fingerprint of a ledger request so a reused idempotency key with a different payload is detected.
/// Each part is length-prefixed so no two different requests can serialise to the same string.
/// </summary>
internal static class RequestHasher
{
    public static string ForPostTransfer(PostTransferRequest request) => Compute(
        [
            "post_transfer", request.IdempotencyKey, request.Reference, request.Type, request.Description,
            .. request.Entries.Select(Describe),
            .. DescribeMetadata(request.Metadata),
        ]);

    public static string ForCreatePending(CreatePendingTransferRequest request) => Compute(
        [
            "create_pending", request.IdempotencyKey, request.Reference, request.Type, request.Description,
            request.DebitAccountId.ToString(), request.CreditAccountId.ToString(),
            Amount(request.Amount.MinorUnits), request.Amount.Currency.Code,
            request.ExpiresAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            .. DescribeMetadata(request.Metadata),
        ]);

    public static string ForPostPending(PostPendingTransferRequest request) => Compute(
        [
            "post_pending", request.IdempotencyKey, request.Reference, request.PendingTransactionId.ToString(), request.Description,
            request.Amount is null ? "full" : Amount(request.Amount.MinorUnits), request.Amount?.Currency.Code,
        ]);

    public static string ForReversal(ReverseTransactionRequest request) => Compute(
        ["reverse", request.IdempotencyKey, request.Reference, request.TransactionId.ToString(), request.Reason]);

    public static string? SerializeMetadata(IReadOnlyDictionary<string, string>? metadata) =>
        metadata is null || metadata.Count == 0
            ? null
            : JsonSerializer.Serialize(new SortedDictionary<string, string>(metadata.ToDictionary(), StringComparer.Ordinal));

    private static string Compute(IEnumerable<string?> parts)
    {
        var builder = new StringBuilder();
        foreach (string? part in parts)
        {
            if (part is null)
            {
                builder.Append("-1|");
                continue;
            }

            builder.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part).Append('|');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static string Describe(EntryRequest entry) =>
        string.Create(CultureInfo.InvariantCulture, $"{entry.AccountId}/{entry.Side}/{entry.Amount.MinorUnits}/{entry.Amount.Currency.Code}");

    private static IEnumerable<string> DescribeMetadata(IReadOnlyDictionary<string, string>? metadata) =>
        metadata is null
            ? []
            : metadata.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");

    private static string Amount(long minorUnits) => minorUnits.ToString(CultureInfo.InvariantCulture);
}
