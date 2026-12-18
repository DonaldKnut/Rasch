using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Rasch.IntegrationTests.Infrastructure;
using Shouldly;

namespace Rasch.IntegrationTests.Identity;

[Collection(ApiTestGroup.Name)]
public sealed class ApiKeyTests
{
    private readonly RaschApiFactory _factory;
    private readonly MerchantFlow _merchants;
    private readonly AuthFlow _auth;

    public ApiKeyTests(RaschApiFactory factory)
    {
        _factory = factory;
        _merchants = new MerchantFlow(factory);
        _auth = _merchants.Auth;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HttpResponseMessage> CreateKeyAsync(AuthFlow auth, string bearer, Guid businessId, params string[] scopes)
    {
        using HttpClient client = auth.Client(bearer);
        return await client.PostAsJsonAsync($"/v1/businesses/{businessId}/api-keys", new { name = "Server key", scopes }, Ct);
    }

    [Fact]
    public async Task SandboxKey_AuthenticatesAsTheBusinessUntilRevoked()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        using HttpResponseMessage created = await CreateKeyAsync(_auth, owner.SessionToken, businessId, "payments.read", "business.read");
        JsonElement key = await created.ShouldHaveStatusAsync(HttpStatusCode.Created);
        string secret = key.GetProperty("secret").GetString()!;
        secret.ShouldStartWith("rk_test_");
        key.GetProperty("environment").GetString().ShouldBe("Sandbox");

        using HttpClient keyClient = _auth.Client(secret);
        using (HttpResponseMessage meResponse = await keyClient.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct))
        {
            JsonElement me = await meResponse.ShouldHaveStatusAsync(HttpStatusCode.OK);
            me.GetProperty("kind").GetString().ShouldBe("api_key");
            me.GetProperty("businessId").GetGuid().ShouldBe(businessId);
            me.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()).ShouldBe(["business.read", "payments.read"]);
        }

        using (HttpResponseMessage business = await keyClient.GetAsync(new Uri($"/v1/businesses/{businessId}", UriKind.Relative), Ct))
        {
            await business.ShouldHaveStatusAsync(HttpStatusCode.OK);
        }

        using HttpClient ownerClient = _auth.Client(owner.SessionToken);
        using (HttpResponseMessage list = await ownerClient.GetAsync(new Uri($"/v1/businesses/{businessId}/api-keys", UriKind.Relative), Ct))
        {
            string body = await list.Content.ReadAsStringAsync(Ct);
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            body.ShouldNotContain(secret);
            body.ShouldContain(key.GetProperty("displayPrefix").GetString()!);
        }

        using (HttpResponseMessage revoke = await ownerClient.DeleteAsync(new Uri($"/v1/businesses/{businessId}/api-keys/{key.GetProperty("id").GetGuid()}", UriKind.Relative), Ct))
        {
            await revoke.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
        }

        using HttpResponseMessage afterRevoke = await keyClient.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        afterRevoke.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Keys_CannotCarryInteractiveOnlyScopes()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        using HttpResponseMessage response = await CreateKeyAsync(_auth, owner.SessionToken, businessId, "members.manage");
        await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.scope_not_allowed");
    }

    [Fact]
    public async Task Keys_CannotExceedTheCreatorsOwnPermissions()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser developer = await _merchants.AddMemberAsync(owner, businessId, "developer");

        using (HttpResponseMessage allowed = await CreateKeyAsync(_auth, developer.SessionToken, businessId, "payments.write"))
        {
            await allowed.ShouldHaveStatusAsync(HttpStatusCode.Created);
        }

        using HttpResponseMessage denied = await CreateKeyAsync(_auth, developer.SessionToken, businessId, "payouts.write");
        await denied.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.scope_not_allowed");
    }

    [Fact]
    public async Task Viewers_CannotManageKeys()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser viewer = await _merchants.AddMemberAsync(owner, businessId, "viewer");

        using HttpResponseMessage response = await CreateKeyAsync(_auth, viewer.SessionToken, businessId, "payments.read");
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Keys_CannotActOnOtherBusinessesOrManageCredentials()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessA = await _merchants.CreateBusinessAsync(owner);
        Guid businessB = await _merchants.CreateBusinessAsync(owner);

        using HttpResponseMessage created = await CreateKeyAsync(_auth, owner.SessionToken, businessA, "business.read");
        string secret = (await created.ShouldHaveStatusAsync(HttpStatusCode.Created)).GetProperty("secret").GetString()!;

        using HttpClient keyClient = _auth.Client(secret);
        using (HttpResponseMessage other = await keyClient.GetAsync(new Uri($"/v1/businesses/{businessB}", UriKind.Relative), Ct))
        {
            other.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using (HttpResponseMessage members = await keyClient.GetAsync(new Uri($"/v1/businesses/{businessA}/members", UriKind.Relative), Ct))
        {
            members.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using HttpResponseMessage mint = await CreateKeyAsync(_auth, secret, businessA, "business.read");
        mint.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ActiveKeysPerBusiness_AreCapped()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        for (int i = 0; i < 10; i++)
        {
            using HttpResponseMessage ok = await CreateKeyAsync(_auth, owner.SessionToken, businessId, "business.read");
            await ok.ShouldHaveStatusAsync(HttpStatusCode.Created);
        }

        using HttpResponseMessage eleventh = await CreateKeyAsync(_auth, owner.SessionToken, businessId, "business.read");
        await eleventh.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.api_key_limit_reached");
    }

    [Fact]
    public async Task Production_LiveKeysRequireAVerifiedBusinessAndEnvironmentsDoNotMix()
    {
        await using WebApplicationFactory<Program> production = MerchantFlow.ProductionHost(_factory);
        var liveAuth = new AuthFlow(production, _factory.Emails);

        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        using (HttpResponseMessage sandboxKey = await CreateKeyAsync(_auth, owner.SessionToken, businessId, "business.read"))
        {
            string testSecret = (await sandboxKey.ShouldHaveStatusAsync(HttpStatusCode.Created)).GetProperty("secret").GetString()!;
            using HttpClient onProduction = liveAuth.Client(testSecret);
            using HttpResponseMessage rejected = await onProduction.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
            rejected.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using (HttpResponseMessage tooEarly = await CreateKeyAsync(liveAuth, owner.SessionToken, businessId, "business.read"))
        {
            await tooEarly.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "identity.business_not_active");
        }

        await _merchants.ActivateAsync(owner, businessId);

        using HttpResponseMessage live = await CreateKeyAsync(liveAuth, owner.SessionToken, businessId, "business.read");
        string liveSecret = (await live.ShouldHaveStatusAsync(HttpStatusCode.Created)).GetProperty("secret").GetString()!;
        liveSecret.ShouldStartWith("rk_live_");

        using (HttpClient liveClient = liveAuth.Client(liveSecret))
        using (HttpResponseMessage me = await liveClient.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct))
        {
            (await me.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("environment").GetString().ShouldBe("Production");
        }

        using HttpClient onSandbox = _auth.Client(liveSecret);
        using HttpResponseMessage sandboxRejects = await onSandbox.GetAsync(new Uri("/v1/me", UriKind.Relative), Ct);
        sandboxRejects.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
