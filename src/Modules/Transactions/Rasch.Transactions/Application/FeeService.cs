using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Rasch.Transactions.Persistence;

namespace Rasch.Transactions.Application;

public sealed record FeeScheduleDto(
    TransactionKind Kind,
    string Currency,
    int PercentageBasisPoints,
    long FlatMinorUnits,
    long? CapMinorUnits,
    bool IsOverride,
    DateTimeOffset? UpdatedAt);

public sealed record SetFeeScheduleRequest(int? PercentageBasisPoints, long? FlatMinorUnits, long? CapMinorUnits);

/// <summary>Platform pricing management for one business, always in its settlement currency.</summary>
internal sealed class PricingAdministration
{
    private readonly FeeService _fees;
    private readonly IBusinessDirectory _businesses;

    public PricingAdministration(FeeService fees, IBusinessDirectory businesses)
    {
        _fees = fees;
        _businesses = businesses;
    }

    public async Task<Result<IReadOnlyList<FeeScheduleDto>>> ListAsync(Guid businessId, CancellationToken cancellationToken)
    {
        BusinessSummaryDto? business = await _businesses.GetBusinessAsync(businessId, cancellationToken);
        return business is null
            ? Result.Failure<IReadOnlyList<FeeScheduleDto>>(TransactionErrors.BusinessNotFound(businessId))
            : Result.Success(await _fees.ListAsync(businessId, business.SettlementCurrency, cancellationToken));
    }

    public async Task<Result<FeeScheduleDto>> SetAsync(Guid businessId, string kind, SetFeeScheduleRequest request, CancellationToken cancellationToken)
    {
        if (ParseKind(kind) is not { } parsed)
        {
            return Result.Failure<FeeScheduleDto>(UnknownKind);
        }

        BusinessSummaryDto? business = await _businesses.GetBusinessAsync(businessId, cancellationToken);
        return business is null
            ? Result.Failure<FeeScheduleDto>(TransactionErrors.BusinessNotFound(businessId))
            : await _fees.SetAsync(businessId, parsed, business.SettlementCurrency, request, cancellationToken);
    }

    public async Task<Result> RemoveAsync(Guid businessId, string kind, CancellationToken cancellationToken)
    {
        if (ParseKind(kind) is not { } parsed)
        {
            return Result.Failure(UnknownKind);
        }

        BusinessSummaryDto? business = await _businesses.GetBusinessAsync(businessId, cancellationToken);
        return business is null
            ? Result.Failure(TransactionErrors.BusinessNotFound(businessId))
            : await _fees.RemoveAsync(businessId, parsed, business.SettlementCurrency, cancellationToken);
    }

    private static readonly Error UnknownKind = TransactionErrors.InvalidRequest("Kind must be 'collection' or 'payout'.");

    private static TransactionKind? ParseKind(string kind) => kind?.ToUpperInvariant() switch
    {
        "COLLECTION" => TransactionKind.Collection,
        "PAYOUT" => TransactionKind.Payout,
        _ => null,
    };
}

/// <summary>
/// Resolves the price of a transaction: a business override if one exists, otherwise the platform default. The fee is
/// computed once at creation and stored on the transaction, so later price changes never alter existing transactions.
/// </summary>
internal sealed class FeeService
{
    private readonly TransactionsDbContext _db;
    private readonly TransactionsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;

    public FeeService(TransactionsDbContext db, IOptions<TransactionsOptions> options, TimeProvider timeProvider, IRequestContext request)
    {
        ArgumentNullException.ThrowIfNull(options);

        _db = db;
        _options = options.Value;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<FeeRule> GetRuleAsync(Guid businessId, TransactionKind kind, Currency currency, CancellationToken cancellationToken)
    {
        FeeSchedule? schedule = await _db.FeeSchedules.AsNoTracking()
            .SingleOrDefaultAsync(f => f.BusinessId == businessId && f.Kind == kind && f.CurrencyCode == currency.Code, cancellationToken);
        return schedule?.Rule ?? DefaultRule(kind);
    }

    public async Task<IReadOnlyList<FeeScheduleDto>> ListAsync(Guid businessId, Currency settlementCurrency, CancellationToken cancellationToken)
    {
        List<FeeSchedule> overrides = await _db.FeeSchedules.AsNoTracking()
            .Where(f => f.BusinessId == businessId && f.CurrencyCode == settlementCurrency.Code)
            .ToListAsync(cancellationToken);

        return Enum.GetValues<TransactionKind>()
            .Select(kind => overrides.SingleOrDefault(f => f.Kind == kind) is { } schedule
                ? ToDto(schedule)
                : ToDto(kind, settlementCurrency.Code, DefaultRule(kind), isOverride: false, updatedAt: null))
            .ToList();
    }

    public async Task<Result<FeeScheduleDto>> SetAsync(
        Guid businessId,
        TransactionKind kind,
        Currency currency,
        SetFeeScheduleRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rule = new FeeRule(request.PercentageBasisPoints ?? 0, request.FlatMinorUnits ?? 0, request.CapMinorUnits);
        if (!rule.IsValid)
        {
            return Result.Failure<FeeScheduleDto>(TransactionErrors.InvalidRequest(
                $"Basis points must be between 0 and {FeeRule.MaxBasisPoints}; flat fee and cap must not be negative."));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        FeeSchedule? schedule = await _db.FeeSchedules
            .SingleOrDefaultAsync(f => f.BusinessId == businessId && f.Kind == kind && f.CurrencyCode == currency.Code, cancellationToken);
        FeeRule? previous = schedule?.Rule;
        if (schedule is null)
        {
            schedule = FeeSchedule.Create(businessId, kind, currency, rule, _request.ActorId, now);
            _db.FeeSchedules.Add(schedule);
        }
        else
        {
            schedule.Update(rule, _request.ActorId, now);
        }

        _db.AuditEntries.Add(AuditEntry.Create(_request, "transactions.fee_schedule.set", AuditOutcome.Success, now, "business", businessId.ToString(),
            new Dictionary<string, string?>
            {
                ["kind"] = kind.ToString(),
                ["currency"] = currency.Code,
                ["previous"] = previous is null ? "default" : Describe(previous),
                ["new"] = Describe(rule),
            }));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException
            || (ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }))
        {
            return Result.Failure<FeeScheduleDto>(TransactionErrors.ConcurrentUpdate);
        }

        return Result.Success(ToDto(schedule));
    }

    public async Task<Result> RemoveAsync(Guid businessId, TransactionKind kind, Currency currency, CancellationToken cancellationToken)
    {
        FeeSchedule? schedule = await _db.FeeSchedules
            .SingleOrDefaultAsync(f => f.BusinessId == businessId && f.Kind == kind && f.CurrencyCode == currency.Code, cancellationToken);
        if (schedule is null)
        {
            return Result.Success();
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _db.FeeSchedules.Remove(schedule);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "transactions.fee_schedule.removed", AuditOutcome.Success, now, "business", businessId.ToString(),
            new Dictionary<string, string?> { ["kind"] = kind.ToString(), ["currency"] = currency.Code, ["previous"] = Describe(schedule.Rule) }));
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private FeeRule DefaultRule(TransactionKind kind)
    {
        FeeRuleOptions options = kind == TransactionKind.Payout ? _options.PayoutFee : _options.CollectionFee;
        var rule = new FeeRule(options.PercentageBasisPoints, options.FlatMinorUnits, options.CapMinorUnits);
        return rule.IsValid ? rule : throw new InvalidOperationException($"Configured default {kind} fee is invalid.");
    }

    private static string Describe(FeeRule rule) =>
        FormattableString.Invariant($"{rule.PercentageBasisPoints}bps+{rule.FlatMinorUnits} cap {rule.CapMinorUnits?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");

    private static FeeScheduleDto ToDto(FeeSchedule schedule) =>
        ToDto(schedule.Kind, schedule.CurrencyCode, schedule.Rule, isOverride: true, schedule.UpdatedAt);

    private static FeeScheduleDto ToDto(TransactionKind kind, string currency, FeeRule rule, bool isOverride, DateTimeOffset? updatedAt) =>
        new(kind, currency, rule.PercentageBasisPoints, rule.FlatMinorUnits, rule.CapMinorUnits, isOverride, updatedAt);
}
