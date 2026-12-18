using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Domain;

/// <summary>Stateless validation of ledger requests, applied before any database work.</summary>
internal static class TransferRules
{
    public const int MaxEntries = 100;
    public const int MaxMetadataEntries = 50;
    public const int MaxMetadataLength = 500;

    public static Result ValidateCommand(ILedgerCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length > JournalTransaction.MaxIdempotencyKeyLength)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Idempotency key is required and must be at most 200 characters."));
        }

        if (string.IsNullOrWhiteSpace(command.Reference) || command.Reference.Length > JournalTransaction.MaxReferenceLength)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Reference is required and must be at most 200 characters."));
        }

        return Result.Success();
    }

    public static Result ValidateDescriptors(string? type, string? description, IReadOnlyDictionary<string, string>? metadata)
    {
        if (string.IsNullOrWhiteSpace(type) || type.Length > JournalTransaction.MaxTypeLength)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Transaction type is required and must be at most 100 characters."));
        }

        if (description?.Length > JournalTransaction.MaxDescriptionLength)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Description must be at most 500 characters."));
        }

        if (metadata is not null && (metadata.Count > MaxMetadataEntries
            || metadata.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Key.Length > 100 || kv.Value is null || kv.Value.Length > MaxMetadataLength)))
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Metadata allows at most 50 entries with keys up to 100 and values up to 500 characters."));
        }

        return Result.Success();
    }

    /// <summary>At least two entries, all amounts positive, and debits equal credits separately in every currency.</summary>
    public static Result ValidateEntries(IReadOnlyList<EntryRequest>? entries)
    {
        if (entries is null || entries.Count < 2)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("A transfer needs at least two entries."));
        }

        if (entries.Count > MaxEntries)
        {
            return Result.Failure(LedgerErrors.InvalidRequest($"A transfer may contain at most {MaxEntries} entries."));
        }

        var netByCurrency = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (EntryRequest? entry in entries)
        {
            if (entry?.Amount is null)
            {
                return Result.Failure(LedgerErrors.InvalidRequest("Every entry needs an account, side and amount."));
            }

            if (!Enum.IsDefined(entry.Side))
            {
                return Result.Failure(LedgerErrors.InvalidRequest("Entry side must be Debit or Credit."));
            }

            if (!entry.Amount.IsPositive)
            {
                return Result.Failure(LedgerErrors.InvalidRequest("Entry amounts must be positive."));
            }

            string code = entry.Amount.Currency.Code;
            long signed = entry.Side == EntrySide.Debit ? entry.Amount.MinorUnits : -entry.Amount.MinorUnits;
            netByCurrency[code] = checked(netByCurrency.GetValueOrDefault(code) + signed);
        }

        foreach ((string currency, long net) in netByCurrency)
        {
            if (net != 0)
            {
                return Result.Failure(LedgerErrors.Unbalanced(currency));
            }
        }

        return Result.Success();
    }

    public static Result ValidateHold(Guid debitAccountId, Guid creditAccountId, Money? amount, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        if (debitAccountId == creditAccountId)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("A hold must move funds between two different accounts."));
        }

        if (amount is null || !amount.IsPositive)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Hold amount must be positive."));
        }

        if (expiresAt <= now)
        {
            return Result.Failure(LedgerErrors.InvalidRequest("Hold expiry must be in the future."));
        }

        return Result.Success();
    }
}
