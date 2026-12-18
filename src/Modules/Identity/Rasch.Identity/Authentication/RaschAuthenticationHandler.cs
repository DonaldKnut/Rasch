using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Rasch.Identity.Application;
using Rasch.Identity.Contracts;
using Rasch.Identity.Domain;
using Rasch.Identity.Persistence;
using Rasch.Identity.Security;
using Rasch.Infrastructure.Context;
using Rasch.Infrastructure.Security;

namespace Rasch.Identity.Authentication;

/// <summary>
/// Resolves <c>Authorization: Bearer</c> credentials: session tokens (<c>rss_</c>) for people and API keys
/// (<c>rk_test_</c>/<c>rk_live_</c>) for servers. Keys from the other environment are rejected outright.
/// </summary>
internal sealed class RaschAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private readonly IdentityDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly RaschIdentityOptions _identityOptions;
    private readonly PlatformEnvironment _environment;

    public RaschAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IdentityDbContext db,
        TimeProvider timeProvider,
        IOptions<RaschIdentityOptions> identityOptions,
        IOptions<PlatformOptions> platform)
        : base(options, logger, encoder)
    {
        _db = db;
        _timeProvider = timeProvider;
        _identityOptions = identityOptions.Value;
        _environment = platform.Value.Environment;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers[HeaderNames.Authorization];
        if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return AuthenticateResult.NoResult();
        }

        string token = header["Bearer ".Length..].Trim();
        if (token.Length is 0 or > 200)
        {
            return AuthenticateResult.Fail("Malformed credential.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (token.StartsWith(SecretTokens.SessionPrefix, StringComparison.Ordinal))
        {
            return await AuthenticateSessionAsync(token, now);
        }

        if (token.StartsWith(SecretTokens.TestKeyPrefix, StringComparison.Ordinal) || token.StartsWith(SecretTokens.LiveKeyPrefix, StringComparison.Ordinal))
        {
            return await AuthenticateApiKeyAsync(token, now);
        }

        return AuthenticateResult.Fail("Unrecognised credential.");
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    private async Task<AuthenticateResult> AuthenticateSessionAsync(string token, DateTimeOffset now)
    {
        string hash = SecretTokens.Hash(token);
        var row = await (
            from session in _db.Sessions
            join user in _db.Users on session.UserId equals user.Id
            where session.TokenHash == hash
            select new { Session = session, user.EmailVerifiedAt, user.PlatformRole, user.LockedUntil })
            .SingleOrDefaultAsync(Context.RequestAborted);

        if (row is null || !row.Session.IsActiveAt(now, _identityOptions.SessionIdleTimeout))
        {
            return AuthenticateResult.Fail("Session is invalid or expired.");
        }

        if (row.LockedUntil is { } lockedUntil && lockedUntil > now)
        {
            return AuthenticateResult.Fail("Account is locked.");
        }

        if (row.Session.Touch(now, TouchInterval))
        {
            await _db.SaveChangesAsync(Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(RaschClaimTypes.Kind, PrincipalKinds.User),
            new(RaschClaimTypes.Subject, row.Session.UserId.ToString()),
            new(RaschClaimTypes.SessionId, row.Session.Id.ToString()),
            new(RaschClaimTypes.MfaVerified, row.Session.MfaVerified ? "true" : "false"),
            new(RaschClaimTypes.EmailVerified, row.EmailVerifiedAt is null ? "false" : "true"),
            new(RaschClaimTypes.Environment, _environment.ToString()),
        };

        // Platform authority only ever rides on a fully authenticated session.
        if (row.Session.MfaVerified && row.PlatformRole is not null)
        {
            claims.Add(new Claim(RaschClaimTypes.PlatformRole, row.PlatformRole));
        }

        return Success(claims);
    }

    private async Task<AuthenticateResult> AuthenticateApiKeyAsync(string token, DateTimeOffset now)
    {
        string expectedPrefix = _environment == PlatformEnvironment.Production ? SecretTokens.LiveKeyPrefix : SecretTokens.TestKeyPrefix;
        if (!token.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return AuthenticateResult.Fail($"This is the {_environment} environment; the key belongs to the other environment.");
        }

        string hash = SecretTokens.Hash(token);
        ApiKey? key = await _db.ApiKeys.SingleOrDefaultAsync(k => k.TokenHash == hash, Context.RequestAborted);
        if (key is null || !key.IsActive || key.Environment != _environment.ToString())
        {
            return AuthenticateResult.Fail("API key is invalid or revoked.");
        }

        if (key.Touch(now, TouchInterval))
        {
            await _db.SaveChangesAsync(Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(RaschClaimTypes.Kind, PrincipalKinds.ApiKey),
            new(RaschClaimTypes.ApiKeyId, key.Id.ToString()),
            new(RaschClaimTypes.BusinessId, key.BusinessId.ToString()),
            new(RaschClaimTypes.Environment, key.Environment),
        };
        claims.AddRange(key.Scopes.Select(scope => new Claim(RaschClaimTypes.Scope, scope)));
        return Success(claims);
    }

    private AuthenticateResult Success(IEnumerable<Claim> claims)
    {
        var identity = new ClaimsIdentity(claims, Scheme.Name, RaschClaimTypes.Subject, null);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}

internal sealed class PlatformPermissionHandler : AuthorizationHandler<PlatformPermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PlatformPermissionRequirement requirement)
    {
        if (context.User.IsMfaVerifiedUser()
            && PlatformRoles.PermissionsOf(context.User.FindFirstValue(RaschClaimTypes.PlatformRole)).Contains(requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
