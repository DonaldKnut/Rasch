using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Rasch.Identity.Contracts;
using Rasch.Infrastructure.Security;
using Rasch.Infrastructure.Web;
using Rasch.Merchants.Application;
using Rasch.Merchants.Contracts;

namespace Rasch.Merchants;

public static class MerchantsEndpoints
{
    public static IEndpointRouteBuilder MapMerchantsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder businesses = app.MapGroup("/v1/businesses").WithTags("Businesses");

        businesses.MapPost("/", async (CreateBusinessRequest request, ClaimsPrincipal user, BusinessService service, CancellationToken ct) =>
            (await service.CreateAsync(user.RequireUserId(), request, ct))
                .ToHttp(created => Results.Created($"/v1/businesses/{created.Id}", created)))
            .RequireVerifiedUser();

        businesses.MapGet("/", async (ClaimsPrincipal user, BusinessService service, CancellationToken ct) =>
            Results.Ok(await service.ListForUserAsync(user.RequireUserId(), ct)))
            .RequireVerifiedUser();

        businesses.MapGet("/{businessId:guid}", async (Guid businessId, ClaimsPrincipal user, BusinessService service, CancellationToken ct) =>
            (await service.GetAsync(businessId, user.GetUserId(), ct)).ToHttp(Results.Ok))
            .RequireBusinessPermission(Permissions.BusinessRead);

        RouteGroupBuilder members = businesses.MapGroup("/{businessId:guid}").WithTags("Team");

        members.MapGet("/members", async (Guid businessId, MembershipService service, CancellationToken ct) =>
            Results.Ok(await service.ListMembersAsync(businessId, ct)))
            .RequireBusinessPermission(Permissions.MembersRead, usersOnly: true);

        members.MapPut("/members/{userId:guid}", async (Guid businessId, Guid userId, ChangeMemberRoleRequest request, ClaimsPrincipal user, MembershipService service, CancellationToken ct) =>
            (await service.ChangeRoleAsync(businessId, user.RequireUserId(), userId, request, ct)).ToHttp(Results.NoContent))
            .RequireBusinessPermission(Permissions.MembersManage, usersOnly: true);

        members.MapDelete("/members/{userId:guid}", async (Guid businessId, Guid userId, ClaimsPrincipal user, MembershipService service, CancellationToken ct) =>
            (await service.RemoveMemberAsync(businessId, user.RequireUserId(), userId, ct)).ToHttp(Results.NoContent))
            .RequireBusinessPermission(Permissions.MembersManage, usersOnly: true);

        members.MapPost("/invitations", async (Guid businessId, InviteMemberRequest request, ClaimsPrincipal user, MembershipService service, CancellationToken ct) =>
            (await service.InviteAsync(businessId, user.RequireUserId(), request, ct))
                .ToHttp(invitation => Results.Created($"/v1/businesses/{businessId}/invitations/{invitation.Id}", invitation)))
            .RequireBusinessPermission(Permissions.MembersManage, usersOnly: true);

        members.MapGet("/invitations", async (Guid businessId, MembershipService service, CancellationToken ct) =>
            Results.Ok(await service.ListPendingInvitationsAsync(businessId, ct)))
            .RequireBusinessPermission(Permissions.MembersManage, usersOnly: true);

        members.MapDelete("/invitations/{invitationId:guid}", async (Guid businessId, Guid invitationId, MembershipService service, CancellationToken ct) =>
            (await service.RevokeInvitationAsync(businessId, invitationId, ct)).ToHttp(Results.NoContent))
            .RequireBusinessPermission(Permissions.MembersManage, usersOnly: true);

        app.MapPost("/v1/invitations/accept", async (AcceptInvitationRequest request, ClaimsPrincipal user, MembershipService service, CancellationToken ct) =>
            (await service.AcceptAsync(user.RequireUserId(), request, ct)).ToHttp(Results.Ok))
            .WithTags("Team")
            .RequireVerifiedUser();

        RouteGroupBuilder kyb = businesses.MapGroup("/{businessId:guid}/kyb").WithTags("Verification");

        kyb.MapGet("/", async (Guid businessId, KybService service, CancellationToken ct) =>
            (await service.GetForBusinessAsync(businessId, ct)).ToHttp(Results.Ok))
            .RequireBusinessPermission(Permissions.KybManage, usersOnly: true);

        kyb.MapPut("/", async (Guid businessId, UpdateKybRequest request, KybService service, CancellationToken ct) =>
            (await service.UpdateAsync(businessId, request, ct)).ToHttp(Results.Ok))
            .RequireBusinessPermission(Permissions.KybManage, usersOnly: true);

        kyb.MapPost("/submit", async (Guid businessId, ClaimsPrincipal user, KybService service, CancellationToken ct) =>
            (await service.SubmitAsync(businessId, user.RequireUserId(), ct)).ToHttp(Results.Ok))
            .RequireBusinessPermission(Permissions.KybManage, usersOnly: true);

        RouteGroupBuilder review = app.MapGroup("/v1/platform/kyb-cases").WithTags("Platform");

        review.MapGet("/", async (KybCaseStatus? status, KybService service, CancellationToken ct) =>
            Results.Ok(await service.ListForReviewAsync(status, ct)))
            .RequirePlatformPermission(Permissions.PlatformKybReview);

        review.MapGet("/{caseId:guid}", async (Guid caseId, KybService service, CancellationToken ct) =>
            (await service.GetCaseAsync(caseId, ct)).ToHttp(Results.Ok))
            .RequirePlatformPermission(Permissions.PlatformKybReview);

        review.MapPost("/{caseId:guid}/decision", async (Guid caseId, KybDecisionRequest request, ClaimsPrincipal user, KybService service, CancellationToken ct) =>
            (await service.DecideAsync(caseId, user.RequireUserId(), request, ct)).ToHttp(Results.Ok))
            .RequirePlatformPermission(Permissions.PlatformKybReview);

        return app;
    }
}
