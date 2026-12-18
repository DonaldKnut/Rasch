using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Rasch.Infrastructure.Security;

namespace Rasch.Infrastructure.Context;

/// <summary>Who is acting and from where. Used for audit and authorization decisions; never for business identity of money.</summary>
public interface IRequestContext
{
    /// <summary><c>user</c>, <c>api_key</c>, <c>anonymous</c> or <c>system</c>.</summary>
    string ActorType { get; }

    string? ActorId { get; }

    string? IpAddress { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}

public static class ActorTypes
{
    public const string System = "system";
    public const string Anonymous = "anonymous";
}

internal sealed class HttpRequestContext : IRequestContext
{
    private readonly IHttpContextAccessor _accessor;

    public HttpRequestContext(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    public string ActorType
    {
        get
        {
            HttpContext? http = _accessor.HttpContext;
            if (http is null)
            {
                return ActorTypes.System;
            }

            return http.User.FindFirstValue(RaschClaimTypes.Kind) ?? ActorTypes.Anonymous;
        }
    }

    public string? ActorId
    {
        get
        {
            ClaimsPrincipal? user = _accessor.HttpContext?.User;
            return user?.FindFirstValue(RaschClaimTypes.Kind) == PrincipalKinds.ApiKey
                ? user.FindFirstValue(RaschClaimTypes.ApiKeyId)
                : user?.FindFirstValue(RaschClaimTypes.Subject);
        }
    }

    public string? IpAddress => _accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => _accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public string? CorrelationId => Activity.Current?.TraceId.ToString() ?? _accessor.HttpContext?.TraceIdentifier;
}
