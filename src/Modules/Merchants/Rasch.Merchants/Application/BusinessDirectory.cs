using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rasch.Identity.Contracts;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Security;
using Rasch.Merchants.Contracts;
using Rasch.Merchants.Domain;
using Rasch.Merchants.Persistence;

namespace Rasch.Merchants.Application;

internal sealed class BusinessDirectory : IBusinessDirectory
{
    private readonly MerchantsDbContext _db;

    public BusinessDirectory(MerchantsDbContext db)
    {
        _db = db;
    }

    public async Task<BusinessSummaryDto?> GetBusinessAsync(Guid businessId, CancellationToken cancellationToken)
    {
        Business? business = await _db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);
        return business is null
            ? null
            : new BusinessSummaryDto(business.Id, business.LegalName, business.TradingName, business.Status, business.CountryCode, business.SettlementCurrency);
    }

    public Task<string?> GetMemberRoleAsync(Guid businessId, Guid userId, CancellationToken cancellationToken) =>
        _db.Memberships.AsNoTracking()
            .Where(m => m.BusinessId == businessId && m.UserId == userId)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(cancellationToken);
}

/// <summary>
/// API keys act only on their own business, within their scopes, while the business is not suspended (and, in
/// production, only once it is verified). Users act through their membership role's permissions.
/// </summary>
internal sealed class BusinessPermissionHandler : AuthorizationHandler<BusinessPermissionRequirement>
{
    private readonly IBusinessDirectory _directory;
    private readonly PlatformEnvironment _environment;

    public BusinessPermissionHandler(IBusinessDirectory directory, IOptions<PlatformOptions> platform)
    {
        _directory = directory;
        _environment = platform.Value.Environment;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BusinessPermissionRequirement requirement)
    {
        if (context.GetRouteBusinessId() is not { } businessId)
        {
            return;
        }

        if (context.User.IsApiKey())
        {
            if (context.User.GetApiKeyBusinessId() != businessId || !context.User.GetScopes().Contains(requirement.Permission))
            {
                return;
            }

            BusinessSummaryDto? business = await _directory.GetBusinessAsync(businessId, CancellationToken.None);
            bool usable = business is not null
                && business.Status != BusinessStatus.Suspended
                && (_environment == PlatformEnvironment.Sandbox || business.Status == BusinessStatus.Active);
            if (usable)
            {
                context.Succeed(requirement);
            }

            return;
        }

        if (context.User.IsMfaVerifiedUser() && context.User.GetUserId() is { } userId)
        {
            string? role = await _directory.GetMemberRoleAsync(businessId, userId, CancellationToken.None);
            if (MerchantRoles.PermissionsOf(role).Contains(requirement.Permission))
            {
                context.Succeed(requirement);
            }
        }
    }
}
