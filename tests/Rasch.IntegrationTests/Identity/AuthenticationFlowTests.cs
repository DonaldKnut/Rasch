using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rasch.Identity.Security;
using Rasch.IntegrationTests.Infrastructure;
using Shouldly;

namespace Rasch.IntegrationTests.Identity;

[Collection(ApiTestGroup.Name)]
public sealed class AuthenticationFlowTests
{
    private readonly RaschApiFactory _factory;
    private readonly AuthFlow _auth;

    public AuthenticationFlowTests(RaschApiFactory factory)
    {
        _factory = factory;
        _auth = new AuthFlow(factory);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewUser_CompletesRegistrationVerificationAndMfa()
    {
        TestUser user = await _auth.CreateUserAsync();

        using HttpClient client = _auth.Client(user.SessionToken);
        using HttpResponseMessage response = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        JsonElement me = await response.ShouldHaveStatusAsync(HttpStatusCode.OK);

        me.GetProperty("kind").GetString().ShouldBe("user");
        me.GetProperty("email").GetString().ShouldBe(user.Email);
        me.GetProperty("emailVerified").GetBoolean().ShouldBeTrue();
        me.GetProperty("mfaEnabled").GetBoolean().ShouldBeTrue();
        me.GetProperty("environment").GetString().ShouldBe("Sandbox");
        user.RecoveryCodes.Count.ShouldBe(10);
    }

    [Fact]
    public async Task Register_DoesNotRevealWhetherAnEmailIsTaken()
    {
        string email = AuthFlow.NewEmail();
        await _auth.RegisterAsync(email);
        await _auth.RegisterAsync(email, "a different long passphrase");

        _factory.Emails.To(email, "email_verification").Count.ShouldBe(1);
        _factory.Emails.To(email, "account_exists").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Register_RejectsWeakPasswords()
    {
        using HttpClient client = _auth.Client();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/auth/register", new { email = AuthFlow.NewEmail(), password = "password1234", displayName = "Weak" }, Ct);
        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.weak_password");
    }

    [Fact]
    public async Task Login_RequiresAVerifiedEmail()
    {
        string email = AuthFlow.NewEmail();
        await _auth.RegisterAsync(email);

        using HttpResponseMessage response = await _auth.PasswordLoginAsync(email, AuthFlow.DefaultPassword);
        await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.email_not_verified");
    }

    [Fact]
    public async Task Login_UnknownEmailAndWrongPassword_AreIndistinguishable()
    {
        TestUser user = await _auth.CreateUserAsync();

        using HttpResponseMessage unknown = await _auth.PasswordLoginAsync(AuthFlow.NewEmail(), AuthFlow.DefaultPassword);
        using HttpResponseMessage wrong = await _auth.PasswordLoginAsync(user.Email, "not the right passphrase");

        await unknown.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_credentials");
        await wrong.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_credentials");
    }

    [Fact]
    public async Task RepeatedWrongPasswords_LockTheAccount()
    {
        TestUser user = await _auth.CreateUserAsync();

        for (int attempt = 1; attempt < 5; attempt++)
        {
            using HttpResponseMessage failed = await _auth.PasswordLoginAsync(user.Email, "not the right passphrase");
            await failed.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_credentials");
        }

        using HttpResponseMessage fifth = await _auth.PasswordLoginAsync(user.Email, "not the right passphrase");
        await fifth.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.account_locked");

        using HttpResponseMessage correct = await _auth.PasswordLoginAsync(user.Email, user.Password);
        await correct.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.account_locked");

        using HttpClient client = _auth.Client(user.SessionToken);
        using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PendingMfaSession_CannotReachProtectedEndpoints()
    {
        TestUser user = await _auth.CreateUserAsync();
        string pending = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");

        using HttpClient client = _auth.Client(pending);
        using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        using HttpResponseMessage create = await client.PostAsJsonAsync(
            "/v1/businesses", new { legalName = "Sneaky Ltd", type = "LimitedCompany", countryCode = "NG" }, Ct);

        me.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        create.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task MfaChallenge_IssuesANewTokenAndRetiresThePendingOne()
    {
        TestUser user = await _auth.CreateUserAsync();
        string pending = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");

        using HttpClient pendingClient = _auth.Client(pending);
        using HttpResponseMessage verify = await pendingClient.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = await AuthFlow.NextTotpCodeAsync(user) }, Ct);
        JsonElement session = await verify.ShouldHaveStatusAsync(HttpStatusCode.OK);
        session.GetProperty("sessionToken").GetString().ShouldNotBe(pending);

        using HttpResponseMessage reuse = await pendingClient.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = "000000" }, Ct);
        reuse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TotpCode_CannotBeReplayed()
    {
        TestUser user = await _auth.CreateUserAsync();
        string pending = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");

        using HttpClient client = _auth.Client(pending);
        using HttpResponseMessage replay = await client.PostAsJsonAsync(
            "/v1/auth/mfa/verify", new { code = Totp.Compute(user.TotpSecret, user.LastTotpStep) }, Ct);
        await replay.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_mfa_code");
    }

    [Fact]
    public async Task RepeatedWrongMfaCodes_LockTheAccountAndRevokeThePendingSession()
    {
        TestUser user = await _auth.CreateUserAsync();
        string pending = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");
        using HttpClient client = _auth.Client(pending);

        for (int attempt = 1; attempt < 5; attempt++)
        {
            using HttpResponseMessage failed = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = "abcde-fghij" }, Ct);
            await failed.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_mfa_code");
        }

        using HttpResponseMessage fifth = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = "abcde-fghij" }, Ct);
        await fifth.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.account_locked");

        using HttpResponseMessage afterLock = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = await AuthFlow.NextTotpCodeAsync(user) }, Ct);
        afterLock.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RecoveryCode_WorksExactlyOnce()
    {
        TestUser user = await _auth.CreateUserAsync();
        string code = user.RecoveryCodes[0];

        string first = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");
        using (HttpClient client = _auth.Client(first))
        using (HttpResponseMessage ok = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code = code.ToUpperInvariant() }, Ct))
        {
            await ok.ShouldHaveStatusAsync(HttpStatusCode.OK);
        }

        string second = await _auth.PendingSessionAsync(user.Email, user.Password, "mfa_challenge");
        using (HttpClient client = _auth.Client(second))
        using (HttpResponseMessage reused = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { code }, Ct))
        {
            await reused.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "identity.invalid_mfa_code");
        }
    }

    [Fact]
    public async Task Logout_RevokesTheSession()
    {
        TestUser user = await _auth.CreateUserAsync();
        using HttpClient client = _auth.Client(user.SessionToken);

        using HttpResponseMessage logout = await client.PostAsync(new Uri("/v1/auth/logout", UriKind.Relative), null, Ct);
        await logout.ShouldHaveStatusAsync(HttpStatusCode.NoContent);

        using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnknownOrMalformedBearerTokens_AreUnauthorized()
    {
        foreach (string token in new[] { "rss_doesnotexist", "rk_test_doesnotexist", "garbage", new string('x', 500) })
        {
            using HttpClient client = _auth.Client(token);
            using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
            me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, token);
        }
    }

    [Fact]
    public async Task PasswordChange_KeepsCurrentSessionAndRevokesOthers()
    {
        TestUser user = await _auth.CreateUserAsync();
        string current = user.SessionToken;
        string other = await _auth.SignInAsync(user);

        using HttpClient currentClient = _auth.Client(current);
        using HttpResponseMessage change = await currentClient.PostAsJsonAsync(
            "/v1/auth/password/change", new { currentPassword = user.Password, newPassword = "an even longer new passphrase" }, Ct);
        await change.ShouldHaveStatusAsync(HttpStatusCode.NoContent);

        using HttpResponseMessage stillValid = await currentClient.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        stillValid.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpClient otherClient = _auth.Client(other);
        using HttpResponseMessage revoked = await otherClient.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        revoked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        _factory.Emails.To(user.Email, "password_changed").Count.ShouldBe(1);
    }

    [Fact]
    public async Task PasswordReset_IsEnumerationSafeAndRevokesAllSessions()
    {
        TestUser user = await _auth.CreateUserAsync();
        using HttpClient anonymous = _auth.Client();

        string unknownEmail = AuthFlow.NewEmail();
        using (HttpResponseMessage unknown = await anonymous.PostAsJsonAsync("/v1/auth/password/forgot", new { email = unknownEmail }, Ct))
        {
            await unknown.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        }

        _factory.Emails.To(unknownEmail, "password_reset").ShouldBeEmpty();

        using (HttpResponseMessage known = await anonymous.PostAsJsonAsync("/v1/auth/password/forgot", new { email = user.Email }, Ct))
        {
            await known.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        }

        string token = _factory.Emails.LatestToken(user.Email, "password_reset");
        const string newPassword = "a brand new reset passphrase";
        using (HttpResponseMessage reset = await anonymous.PostAsJsonAsync("/v1/auth/password/reset", new { token, newPassword }, Ct))
        {
            await reset.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
        }

        using (HttpResponseMessage reused = await anonymous.PostAsJsonAsync("/v1/auth/password/reset", new { token, newPassword = "yet another new passphrase" }, Ct))
        {
            await reused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.invalid_token");
        }

        using HttpClient oldSession = _auth.Client(user.SessionToken);
        using HttpResponseMessage me = await oldSession.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using HttpResponseMessage oldPassword = await _auth.PasswordLoginAsync(user.Email, user.Password);
        oldPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        user.Password = newPassword;
        await _auth.SignInAsync(user);
    }

    [Fact]
    public async Task PlatformRoleChanges_RequirePlatformPermission()
    {
        TestUser user = await _auth.CreateUserAsync();
        TestUser target = await _auth.CreateUserAsync();

        using HttpClient client = _auth.Client(user.SessionToken);
        using HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/v1/platform/users/{target.UserId}/platform-role", new { role = "platform_admin" }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task BootstrapAdmin_CannotChangeTheirOwnRole()
    {
        TestUser admin = await new MerchantFlow(_factory).GetPlatformAdminAsync();

        using HttpClient client = _auth.Client(admin.SessionToken);
        using HttpResponseMessage me = await client.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        (await me.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("platformRole").GetString().ShouldBe("platform_admin");

        using HttpResponseMessage response = await client.PutAsJsonAsync(
            $"/v1/platform/users/{admin.UserId}/platform-role", new { role = (string?)null }, Ct);
        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.invalid_request");
    }
}
