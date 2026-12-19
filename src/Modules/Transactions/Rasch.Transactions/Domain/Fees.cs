using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;
using Rasch.Transactions.Contracts;

namespace Rasch.Transactions.Domain;

/// <summary>
/// Percentage plus flat fee, optionally capped. The percentage part rounds half away from zero to whole minor units,
/// so the result never depends on floating-point arithmetic.
/// </summary>
internal sealed record FeeRule(int PercentageBasisPoints, long FlatMinorUnits, long? CapMinorUnits)
{
    public const int MaxBasisPoints = 10_000;

    public static readonly FeeRule Free = new(0, 0, null);

    public bool IsValid =>
        PercentageBasisPoints is >= 0 and <= MaxBasisPoints
        && FlatMinorUnits >= 0
        && CapMinorUnits is null or >= 0;

    public Money Calculate(Money amount)
    {
        if (!IsValid)
        {
            throw new InvalidOperationException("Fee rule is invalid.");
        }

        Money fee = amount.MultiplyByRate(PercentageBasisPoints / 10_000m, MidpointRounding.AwayFromZero)
            + Money.FromMinorUnits(FlatMinorUnits, amount.Currency);

        return CapMinorUnits is { } cap && fee.MinorUnits > cap
            ? Money.FromMinorUnits(cap, amount.Currency)
            : fee;
    }
}

/// <summary>A business-specific price that overrides the platform default for one kind of transaction in one currency.</summary>
internal sealed class FeeSchedule : Entity<Guid>
{
    private FeeSchedule()
        : base(Guid.Empty)
    {
        CurrencyCode = string.Empty;
    }

    public Guid BusinessId { get; private set; }

    public TransactionKind Kind { get; private set; }

    public string CurrencyCode { get; private set; }

    public int PercentageBasisPoints { get; private set; }

    public long FlatMinorUnits { get; private set; }

    public long? CapMinorUnits { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    public FeeRule Rule => new(PercentageBasisPoints, FlatMinorUnits, CapMinorUnits);

    public static FeeSchedule Create(Guid businessId, TransactionKind kind, Currency currency, FeeRule rule, string? updatedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(currency);
        var schedule = new FeeSchedule
        {
            Id = Guid.CreateVersion7(now),
            BusinessId = businessId,
            Kind = kind,
            CurrencyCode = currency.Code,
        };
        schedule.Update(rule, updatedBy, now);
        return schedule;
    }

    public void Update(FeeRule rule, string? updatedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (!rule.IsValid)
        {
            throw new ArgumentException("Fee rule is invalid.", nameof(rule));
        }

        PercentageBasisPoints = rule.PercentageBasisPoints;
        FlatMinorUnits = rule.FlatMinorUnits;
        CapMinorUnits = rule.CapMinorUnits;
        UpdatedBy = updatedBy;
        UpdatedAt = now;
    }
}
