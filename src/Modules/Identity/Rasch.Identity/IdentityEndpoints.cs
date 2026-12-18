using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rasch.Identity.Application;
using Rasch.Identity.Contracts;
using Rasch.Identity.Persistence;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Security;
using Rasch.Infrastructure.Web;

namespace Rasch.Identity;

public static class IdentityEndpoints
{
    public const string AuthRateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder auth = app.MapGroup("/v1/auth").WithTags("Authentication").RequireRateLimiting(AuthRateLimitPolicy);

        auth.MapPost("/register", async (RegisterRequest request, AuthService service, CancellationToken ct) =>
            (await service.RegisterAsync(request, ct)).ToHttp(() => Results.Accepted(value: new { status = "check_your_email" })))
            .AllowAnonymous();

        auth.MapPost("/verify-email", async (TokenRequest request, AuthService service, CancellationToken ct) =>
            (await service.VerifyEmailAsync(request.Token, ct)).ToHttp(Results.NoContent))
            .AllowAnonymous();

        auth.MapPost("/login", async (LoginRequest request, AuthService service, CancellationToken ct) =>
            (await service.LoginAsync(request, ct)).ToHttp(Results.Ok))
            .AllowAnonymous();

        auth.MapPost("/mfa/totp/enroll", async (ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            (await service.BeginTotpEnrollmentAsync(user.RequireUserId(), ct)).ToHttp(Results.Ok))
            .RequireUserPendingMfa();

        auth.MapPost("/mfa/totp/confirm", async (MfaCodeRequest request, ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            (await service.ConfirmTotpEnrollmentAsync(user.RequireUserId(), user.GetSessionId()!.Value, request.Code ?? string.Empty, ct)).ToHttp(Results.Ok))
            .RequireUserPendingMfa();

        auth.MapPost("/mfa/verify", async (MfaCodeRequest request, ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            (await service.VerifyMfaAsync(user.RequireUserId(), user.GetSessionId()!.Value, request.Code ?? string.Empty, ct)).ToHttp(Results.Ok))
            .RequireUserPendingMfa();

        auth.MapPost("/logout", async (ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
        {
            await service.LogoutAsync(user.GetSessionId()!.Value, ct);
            return Results.NoContent();
        }).RequireUserPendingMfa();

        auth.MapPost("/password/change", async (ChangePasswordRequest request, ClaimsPrincipal user, AuthService service, CancellationToken ct) =>
            (await service.ChangePasswordAsync(user.RequireUserId(), user.GetSessionId()!.Value, request, ct)).ToHttp(Results.NoContent))
            .RequireVerifiedUser();

        auth.MapPost("/password/forgot", async (ForgotPasswordRequest request, AuthService service, CancellationToken ct) =>
        {
            await service.RequestPasswordResetAsync(request, ct);
            return Results.Accepted(value: new { status = "check_your_email" });
        }).AllowAnonymous();

        auth.MapPost("/password/reset", async (ResetPasswordRequest request, AuthService service, CancellationToken ct) =>
            (await service.ResetPasswordAsync(request, ct)).ToHttp(Results.NoContent))
            .AllowAnonymous();

        app.MapGet("/v1/me", GetMeAsync)
            .WithTags("Authentication")
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(RaschAuthentication.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new MfaCompletedRequirement()));

        RouteGroupBuilder keys = app.MapGroup("/v1/businesses/{businessId:guid}/api-keys").WithTags("API keys");

        keys.MapPost("/", async (Guid businessId, CreateApiKeyRequest request, ClaimsPrincipal user, ApiKeyService service, CancellationToken ct) =>
            (await service.CreateAsync(businessId, user.RequireUserId(), request, ct))
                .ToHttp(created => Results.Created($"/v1/businesses/{businessId}/api-keys/{created.Id}", created)))
            .RequireBusinessPermission(Permissions.ApiKeysManage, usersOnly: true);

        keys.MapGet("/", async (Guid businessId, ApiKeyService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(businessId, ct)))
            .RequireBusinessPermission(Permissions.ApiKeysManage, usersOnly: true);

        keys.MapDelete("/{keyId:guid}", async (Guid businessId, Guid keyId, ClaimsPrincipal user, ApiKeyService service, CancellationToken ct) =>
            (await service.RevokeAsync(businessId, keyId, user.RequireUserId(), ct)).ToHttp(Results.NoContent))
            .RequireBusinessPermission(Permissions.ApiKeysManage, usersOnly: true);

        app.MapPut("/v1/platform/users/{userId:guid}/platform-role",
            async (Guid userId, SetPlatformRoleRequest request, ClaimsPrincipal user, PlatformRoleService service, CancellationToken ct) =>
                userId == user.RequireUserId()
                    ? IdentityErrors.InvalidRequest("You cannot change your own platform role.").ToProblem()
                    : (await service.SetRoleAsync(userId, request.Role, ct)).ToHttp(Results.NoContent))
            .WithTags("Platform")
            .RequirePlatformPermission(Permissions.PlatformUsersManage);

        return app;
    }

    private static async Task<IResult> GetMeAsync(ClaimsPrincipal principal, IdentityDbContext db, IOptions<PlatformOptions> platform, CancellationToken ct)
    {
        string environment = platform.Value.Environment.ToString();
        if (principal.IsApiKey())
        {
            return Results.Ok(new MeResponse(PrincipalKinds.ApiKey, null, null, null, null, null, null,
                principal.GetApiKeyBusinessId(), principal.GetScopes().Order(StringComparer.Ordinal).ToList(), environment));
        }

        Guid userId = principal.RequireUserId();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Email, u.DisplayName, u.EmailVerifiedAt, u.MfaEnabledAt, u.PlatformRole })
            .SingleAsync(ct);

        return Results.Ok(new MeResponse(PrincipalKinds.User, userId, user.Email, user.DisplayName, user.EmailVerifiedAt is not null,
            user.MfaEnabledAt is not null, user.PlatformRole, null, null, environment));
    }
}
