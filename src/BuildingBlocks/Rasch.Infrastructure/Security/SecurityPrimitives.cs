using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Rasch.Infrastructure.Security;

public static class RaschAuthentication
{
    public const string Scheme = "Rasch";
}

public static class RaschClaimTypes
{
    public const string Subject = "sub";
    public const string Kind = "rasch:kind";
    public const string SessionId = "rasch:sid";
    public const string MfaVerified = "rasch:mfa";
    public const string EmailVerified = "rasch:email_verified";
    public const string BusinessId = "rasch:business";
    public const string ApiKeyId = "rasch:api_key";
    public const string Scope = "rasch:scope";
    public const string PlatformRole = "rasch:platform_role";
    public const string Environment = "rasch:environment";
}

public static class PrincipalKinds
{
    public const string User = "user";
    public const string ApiKey = "api_key";
}

/// <summary>Users must have completed MFA in this session. API keys pass (they are a separate credential type).</summary>
public sealed class MfaCompletedRequirement : IAuthorizationRequirement;

/// <summary>Only an interactive user may perform this action (not an API key).</summary>
public sealed class UserPrincipalRequirement : IAuthorizationRequirement;

/// <summary>The caller holds <see cref="Permission"/> on the business identified by the <c>businessId</c> route value.</summary>
public sealed record BusinessPermissionRequirement(string Permission) : IAuthorizationRequirement
{
    public const string RouteValueName = "businessId";
}

/// <summary>The caller is platform staff holding <see cref="Permission"/>.</summary>
public sealed record PlatformPermissionRequirement(string Permission) : IAuthorizationRequirement;

internal sealed class MfaCompletedHandler : AuthorizationHandler<MfaCompletedRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MfaCompletedRequirement requirement)
    {
        if (context.User.IsApiKey() || context.User.IsMfaVerifiedUser())
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

internal sealed class UserPrincipalHandler : AuthorizationHandler<UserPrincipalRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, UserPrincipalRequirement requirement)
    {
        if (context.User.FindFirstValue(RaschClaimTypes.Kind) == PrincipalKinds.User)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

public static class PrincipalExtensions
{
    public static bool IsApiKey(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(RaschClaimTypes.Kind) == PrincipalKinds.ApiKey;

    public static bool IsMfaVerifiedUser(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(RaschClaimTypes.Kind) == PrincipalKinds.User
        && principal.FindFirstValue(RaschClaimTypes.MfaVerified) == "true";

    public static Guid? GetUserId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(RaschClaimTypes.Kind) == PrincipalKinds.User
        && Guid.TryParse(principal.FindFirstValue(RaschClaimTypes.Subject), out Guid id) ? id : null;

    public static Guid RequireUserId(this ClaimsPrincipal principal) =>
        principal.GetUserId() ?? throw new InvalidOperationException("The endpoint requires an authenticated user.");

    public static Guid? GetSessionId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(RaschClaimTypes.SessionId), out Guid id) ? id : null;

    public static Guid? GetApiKeyBusinessId(this ClaimsPrincipal principal) =>
        principal.IsApiKey() && Guid.TryParse(principal.FindFirstValue(RaschClaimTypes.BusinessId), out Guid id) ? id : null;

    public static IReadOnlySet<string> GetScopes(this ClaimsPrincipal principal) =>
        principal.FindAll(RaschClaimTypes.Scope).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
}

public static class EndpointAuthorizationExtensions
{
    /// <summary>Authenticated user who has completed MFA.</summary>
    public static TBuilder RequireVerifiedUser<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(RaschAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new UserPrincipalRequirement(), new MfaCompletedRequirement()));

    /// <summary>Authenticated user, MFA not yet completed (used only by MFA enrolment and challenge endpoints).</summary>
    public static TBuilder RequireUserPendingMfa<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(RaschAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new UserPrincipalRequirement()));

    /// <summary>MFA-verified user or API key holding <paramref name="permission"/> on the route's business.</summary>
    public static TBuilder RequireBusinessPermission<TBuilder>(this TBuilder builder, string permission, bool usersOnly = false)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy =>
        {
            policy.AddAuthenticationSchemes(RaschAuthentication.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new MfaCompletedRequirement(), new BusinessPermissionRequirement(permission));
            if (usersOnly)
            {
                policy.AddRequirements(new UserPrincipalRequirement());
            }
        });

    public static TBuilder RequirePlatformPermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(RaschAuthentication.Scheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new UserPrincipalRequirement(), new MfaCompletedRequirement(), new PlatformPermissionRequirement(permission)));

    /// <summary>Reads the <c>businessId</c> route value from the HTTP request being authorized.</summary>
    public static Guid? GetRouteBusinessId(this AuthorizationHandlerContext context) =>
        context.Resource is HttpContext http
        && Guid.TryParse(http.GetRouteValue(BusinessPermissionRequirement.RouteValueName)?.ToString(), out Guid id)
            ? id
            : null;
}
