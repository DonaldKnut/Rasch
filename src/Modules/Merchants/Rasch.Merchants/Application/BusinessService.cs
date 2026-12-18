using Microsoft.EntityFrameworkCore;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Merchants.Contracts;
using Rasch.Merchants.Domain;
using Rasch.Merchants.Persistence;
using Rasch.SharedKernel.Results;
using IdentityRoles = Rasch.Identity.Contracts.MerchantRoles;

namespace Rasch.Merchants.Application;

internal sealed class BusinessService
{
    private readonly MerchantsDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;

    public BusinessService(MerchantsDbContext db, TimeProvider timeProvider, IRequestContext request)
    {
        _db = db;
        _timeProvider = timeProvider;
        _request = request;
    }

    /// <summary>Creates the business in Onboarding with the caller as Owner and an empty draft verification case.</summary>
    public async Task<Result<BusinessDto>> CreateAsync(Guid userId, CreateBusinessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string legalName = request.LegalName?.Trim() ?? string.Empty;
        if (legalName.Length is 0 or > Business.MaxNameLength)
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvalidRequest("Legal name is required and must be at most 200 characters."));
        }

        string? tradingName = string.IsNullOrWhiteSpace(request.TradingName) ? null : request.TradingName.Trim();
        if (tradingName is { Length: > Business.MaxNameLength })
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvalidRequest("Trading name must be at most 200 characters."));
        }

        if (request.Type is not { } type || !Enum.IsDefined(type))
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvalidRequest("A valid business type is required."));
        }

        string countryCode = request.CountryCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!SupportedCountries.TryGetSettlementCurrency(countryCode, out _))
        {
            return Result.Failure<BusinessDto>(MerchantErrors.InvalidRequest(
                $"Country must be one of: {string.Join(", ", SupportedCountries.Codes)}."));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var business = Business.Create(legalName, tradingName, type, countryCode, userId, now);
        _db.Businesses.Add(business);
        _db.Memberships.Add(Membership.Create(business.Id, userId, IdentityRoles.Owner, now));
        _db.KybCases.Add(KybCase.Open(business.Id, now));
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.business.created", AuditOutcome.Success, now, "business", business.Id.ToString(),
            new Dictionary<string, string?> { ["country"] = countryCode, ["type"] = type.ToString() }));
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(ToDto(business, IdentityRoles.Owner));
    }

    public async Task<IReadOnlyList<BusinessDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await (
            from membership in _db.Memberships.AsNoTracking()
            join business in _db.Businesses.AsNoTracking() on membership.BusinessId equals business.Id
            where membership.UserId == userId
            orderby business.CreatedAt
            select new { Business = business, membership.Role })
            .ToListAsync(cancellationToken);

        return rows.Select(r => ToDto(r.Business, r.Role)).ToList();
    }

    public async Task<Result<BusinessDto>> GetAsync(Guid businessId, Guid? userId, CancellationToken cancellationToken)
    {
        Business? business = await _db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);
        if (business is null)
        {
            return Result.Failure<BusinessDto>(MerchantErrors.BusinessNotFound(businessId));
        }

        string? role = userId is null
            ? null
            : await _db.Memberships.AsNoTracking()
                .Where(m => m.BusinessId == businessId && m.UserId == userId)
                .Select(m => m.Role)
                .SingleOrDefaultAsync(cancellationToken);

        return Result.Success(ToDto(business, role));
    }

    internal static BusinessDto ToDto(Business business, string? role) => new(
        business.Id,
        business.LegalName,
        business.TradingName,
        business.Type,
        business.CountryCode,
        business.SettlementCurrency.Code,
        business.Status,
        business.CreatedAt,
        business.ActivatedAt,
        role);
}
