using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Domain;

/// <summary>
/// An immutable, balanced set of journal entries. Once committed it is never updated or deleted;
/// the database enforces this independently of application code.
/// </summary>
internal sealed class JournalTransaction : AggregateRoot<Guid>
{
    public const int MaxReferenceLength = 200;
    public const int MaxIdempotencyKeyLength = 200;
    public const int MaxTypeLength = 100;
    public const int MaxDescriptionLength = 500;

    private readonly List<JournalEntry> _entries = [];

    private JournalTransaction()
        : base(Guid.Empty)
    {
        Reference = string.Empty;
        IdempotencyKey = string.Empty;
        RequestHash = string.Empty;
        Type = string.Empty;
    }

    public string Reference { get; private set; }

    public string IdempotencyKey { get; private set; }

    public string RequestHash { get; private set; }

    public LedgerTransactionKind Kind { get; private set; }

    public string Type { get; private set; }

    public string? Description { get; private set; }

    public string? Metadata { get; private set; }

    public Guid? PendingTransactionId { get; private set; }

    public Guid? ReversesTransactionId { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }

    public IReadOnlyList<JournalEntry> Entries => _entries;

    public static JournalTransaction Record(
        LedgerTransactionKind kind,
        ILedgerCommand command,
        string requestHash,
        string type,
        string? description,
        string? metadata,
        IEnumerable<(Guid AccountId, EntrySide Side, long Amount, string CurrencyCode)> entries,
        DateTimeOffset now,
        Guid? pendingTransactionId = null,
        Guid? reversesTransactionId = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(entries);

        var transaction = new JournalTransaction
        {
            Id = Guid.CreateVersion7(now),
            Reference = command.Reference,
            IdempotencyKey = command.IdempotencyKey,
            RequestHash = requestHash,
            Kind = kind,
            Type = type,
            Description = description,
            Metadata = metadata,
            PendingTransactionId = pendingTransactionId,
            ReversesTransactionId = reversesTransactionId,
            PostedAt = now,
        };

        foreach ((Guid accountId, EntrySide side, long amount, string currencyCode) in entries)
        {
            transaction._entries.Add(JournalEntry.Create(transaction.Id, accountId, side, amount, currencyCode, now));
        }

        transaction.Raise(new LedgerTransactionRecorded(
            transaction.Id, transaction.Reference, kind, type, pendingTransactionId, reversesTransactionId, now));

        return transaction;
    }

    public LedgerTransactionDto ToDto(bool wasReplayed) => new(
        Id,
        Reference,
        IdempotencyKey,
        Kind,
        Type,
        Description,
        PendingTransactionId,
        ReversesTransactionId,
        PostedAt,
        _entries
            .OrderBy(e => e.Sequence)
            .ThenBy(e => e.Id)
            .Select(e => new LedgerEntryDto(e.Id, e.Sequence, e.AccountId, e.Side, Money.FromMinorUnits(e.Amount, Currency.FromCode(e.CurrencyCode))))
            .ToList(),
        wasReplayed);
}

internal sealed class JournalEntry
{
    private JournalEntry()
    {
        CurrencyCode = string.Empty;
    }

    public Guid Id { get; private set; }

    /// <summary>Database-assigned, strictly increasing within the ledger; used for statement cursors.</summary>
    public long Sequence { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid AccountId { get; private set; }

    public EntrySide Side { get; private set; }

    public long Amount { get; private set; }

    public string CurrencyCode { get; private set; }

    public static JournalEntry Create(Guid transactionId, Guid accountId, EntrySide side, long amount, string currencyCode, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Journal entry amounts must be positive.");
        }

        return new JournalEntry
        {
            Id = Guid.CreateVersion7(now),
            TransactionId = transactionId,
            AccountId = accountId,
            Side = side,
            Amount = amount,
            CurrencyCode = currencyCode,
        };
    }
}
