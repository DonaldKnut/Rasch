using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Rasch.Identity.Contracts;
using Rasch.Infrastructure.Security;
using Rasch.Infrastructure.Web;
using Rasch.Transactions.Application;

namespace Rasch.Transactions;

/// <summary>
/// Platform operations endpoints. Merchant-facing payout and collection APIs are added with the public API (Phase 5)
/// on top of <see cref="Contracts.ITransactionProcessor"/>.
/// </summary>
public static class TransactionsEndpoints
{
    public static IEndpointRouteBuilder MapTransactionsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder platform = app.MapGroup("/v1/platform").WithTags("Platform");

        platform.MapGet("/transactions/{transactionId:guid}", async (Guid transactionId, TransactionOperations operations, CancellationToken ct) =>
            (await operations.GetDetailAsync(transactionId, ct)).ToHttp(Results.Ok))
            .RequirePlatformPermission(Permissions.PlatformTransactionsRead);

        platform.MapGet("/transactions/attention", async (TransactionOperations operations, CancellationToken ct) =>
            Results.Ok(await operations.ListRequiringAttentionAsync(ct)))
            .RequirePlatformPermission(Permissions.PlatformTransactionsRead);

        platform.MapGet("/businesses/{businessId:guid}/fees", async (Guid businessId, PricingAdministration pricing, CancellationToken ct) =>
            (await pricing.ListAsync(businessId, ct)).ToHttp(Results.Ok))
            .RequirePlatformPermission(Permissions.PlatformPricingManage);

        platform.MapPut("/businesses/{businessId:guid}/fees/{kind}", async (Guid businessId, string kind, SetFeeScheduleRequest request, PricingAdministration pricing, CancellationToken ct) =>
            (await pricing.SetAsync(businessId, kind, request, ct)).ToHttp(Results.Ok))
            .RequirePlatformPermission(Permissions.PlatformPricingManage);

        platform.MapDelete("/businesses/{businessId:guid}/fees/{kind}", async (Guid businessId, string kind, PricingAdministration pricing, CancellationToken ct) =>
            (await pricing.RemoveAsync(businessId, kind, ct)).ToHttp(Results.NoContent))
            .RequirePlatformPermission(Permissions.PlatformPricingManage);

        return app;
    }
}
