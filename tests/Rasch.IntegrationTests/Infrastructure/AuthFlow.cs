using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Rasch.Identity.Security;
using Shouldly;

namespace Rasch.IntegrationTests.Infrastructure;

internal sealed class TestUser
{
    public required string Email { get; init; }

    public required string Password { get; set; }

    public required Guid UserId { get; init; }

    public required byte[] TotpSecret { get; init; }

    public required string SessionToken { get; set; }

    public required IReadOnlyList<string> RecoveryCodes { get; init; }

    public long LastTotpStep { get; set; }
}

/// <summary>Drives the public HTTP API the way a dashboard would: register, verify email, sign in, complete MFA.</summary>
internal sealed class AuthFlow
{
    public const string DefaultPassword = "correct horse battery staple";

    private readonly WebApplicationFactory<Program> _host;
    private readonly CapturingEmailSender _emails;

    public AuthFlow(WebApplicationFactory<Program> host, CapturingEmailSender emails)
    {
        _host = host;
        _emails = emails;
    }

    public AuthFlow(RaschApiFactory factory)
        : this(factory, factory.Emails)
    {
    }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string NewEmail(string label = "user") => $"{label}-{Guid.NewGuid():N}@rasch.test";

    public HttpClient Client(string? bearerToken = null)
    {
        HttpClient client = _host.CreateClient();
        if (bearerToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        return client;
    }

    public async Task RegisterAsync(string email, string password = DefaultPassword)
    {
        using HttpClient client = Client();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/v1/auth/register", new { email, password, displayName = "Test User" }, Ct);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
    }

    public async Task VerifyEmailAsync(string email)
    {
        using HttpClient client = Client();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/auth/verify-email", new { token = _emails.LatestToken(email, "email_verification") }, Ct);
        await response.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
    }

    public async Task<HttpResponseMessage> PasswordLoginAsync(string email, string password)
    {
        using HttpClient client = Client();
        return await client.PostAsJsonAsync("/v1/auth/login", new { email, password }, Ct);
    }

    /// <returns>The pending (pre-MFA) session token.</returns>
    public async Task<string> PendingSessionAsync(string email, string password, string expectedNextStep)
    {
        using HttpResponseMessage response = await PasswordLoginAsync(email, password);
        JsonElement body = await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        body.GetProperty("nextStep").GetString().ShouldBe(expectedNextStep);
        return body.GetProperty("sessionToken").GetString()!;
    }

    /// <summary>Registers, verifies the email, enrols TOTP and returns a user with a fully authenticated session.</summary>
    public async Task<TestUser> CreateUserAsync(string? email = null, string password = DefaultPassword)
    {
        email ??= NewEmail();
        await RegisterAsync(email, password);
        await VerifyEmailAsync(email);
        string pending = await PendingSessionAsync(email, password, "mfa_enrollment");

        using HttpClient pendingClient = Client(pending);
        using HttpResponseMessage enroll = await pendingClient.PostAsync(new Uri("/v1/auth/mfa/totp/enroll", UriKind.Relative), null, Ct);
        JsonElement enrollment = await enroll.ShouldHaveStatusAsync(HttpStatusCode.OK);
        byte[] secret = Totp.FromBase32(enrollment.GetProperty("secret").GetString()!);

        long step = Totp.TimeStepAt(DateTimeOffset.UtcNow);
        using HttpResponseMessage confirm = await pendingClient.PostAsJsonAsync("/v1/auth/mfa/totp/confirm", new { code = Totp.Compute(secret, step) }, Ct);
        JsonElement session = await confirm.ShouldHaveStatusAsync(HttpStatusCode.OK);
        string token = session.GetProperty("sessionToken").GetString()!;

        using HttpClient client = Client(token);
        using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        JsonElement profile = await me.ShouldHaveStatusAsync(HttpStatusCode.OK);

        return new TestUser
        {
            Email = email,
            Password = password,
            UserId = profile.GetProperty("userId").GetGuid(),
            TotpSecret = secret,
            SessionToken = token,
            RecoveryCodes = session.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList(),
            LastTotpStep = step,
        };
    }

    /// <summary>Signs in again (password + TOTP) and replaces <see cref="TestUser.SessionToken"/>.</summary>
    public async Task<string> SignInAsync(TestUser user)
    {
        string pending = await PendingSessionAsync(user.Email, user.Password, "mfa_challenge");
        using HttpClient client = Client(pending);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = await NextTotpCodeAsync(user) }, Ct);
        JsonElement body = await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        user.SessionToken = body.GetProperty("sessionToken").GetString()!;
        return user.SessionToken;
    }

    /// <summary>A code for a time step not yet used by this user, waiting for the clock if the ±1 step window is exhausted.</summary>
    public static async Task<string> NextTotpCodeAsync(TestUser user)
    {
        while (true)
        {
            long current = Totp.TimeStepAt(DateTimeOffset.UtcNow);
            long step = Math.Max(current - 1, user.LastTotpStep + 1);
            if (step <= current + 1)
            {
                user.LastTotpStep = step;
                return Totp.Compute(user.TotpSecret, step);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        }
    }
}

internal static class HttpAssertions
{
    /// <summary>Asserts the status (showing the body on mismatch) and returns the JSON body, if any.</summary>
    public static async Task<JsonElement> ShouldHaveStatusAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(expected, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} returned: {body}");
        return string.IsNullOrWhiteSpace(body) ? default : JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>Asserts an RFC 9457 problem response with the given status and Rasch error code.</summary>
    public static async Task ShouldBeProblemAsync(this HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        JsonElement body = await response.ShouldHaveStatusAsync(expected);
        body.GetProperty("code").GetString().ShouldBe(code);
    }
}
