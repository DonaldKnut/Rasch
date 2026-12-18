using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rasch.IntegrationTests.Infrastructure;
using Shouldly;

namespace Rasch.IntegrationTests.Merchants;

[Collection(ApiTestGroup.Name)]
public sealed class TeamTests
{
    private readonly RaschApiFactory _factory;
    private readonly MerchantFlow _merchants;
    private readonly AuthFlow _auth;

    public TeamTests(RaschApiFactory factory)
    {
        _factory = factory;
        _merchants = new MerchantFlow(factory);
        _auth = _merchants.Auth;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> ChangeRoleAsync(TestUser actor, Guid businessId, Guid userId, string role)
    {
        using HttpClient client = _auth.Client(actor.SessionToken);
        return await client.PutAsJsonAsync($"/v1/businesses/{businessId}/members/{userId}", new { role }, Ct);
    }

    [Fact]
    public async Task NewBusiness_StartsOnboardingWithTheCreatorAsOwner()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner, "GH");

        using HttpClient client = _auth.Client(owner.SessionToken);
        using HttpResponseMessage response = await client.GetAsync(new Uri($"/v1/businesses/{businessId}", UriKind.Relative), Ct);
        JsonElement business = await response.ShouldHaveStatusAsync(HttpStatusCode.OK);

        business.GetProperty("status").GetString().ShouldBe("Onboarding");
        business.GetProperty("role").GetString().ShouldBe("owner");
        business.GetProperty("settlementCurrency").GetString().ShouldBe("GHS");

        using HttpResponseMessage list = await client.GetAsync(new Uri("/v1/businesses", UriKind.Relative), Ct);
        (await list.ShouldHaveStatusAsync(HttpStatusCode.OK)).EnumerateArray().Select(b => b.GetProperty("id").GetGuid()).ShouldContain(businessId);
    }

    [Fact]
    public async Task CreateBusiness_RejectsUnsupportedCountries()
    {
        TestUser owner = await _auth.CreateUserAsync();
        using HttpClient client = _auth.Client(owner.SessionToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/businesses", new { legalName = "Elsewhere Inc", type = "LimitedCompany", countryCode = "US" }, Ct);
        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "merchants.invalid_request");
    }

    [Fact]
    public async Task NonMembers_CannotSeeABusiness()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser stranger = await _auth.CreateUserAsync();

        using HttpClient client = _auth.Client(stranger.SessionToken);
        using HttpResponseMessage response = await client.GetAsync(new Uri($"/v1/businesses/{businessId}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Invitation_AddsTheInviteeWithTheInvitedRole()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser developer = await _merchants.AddMemberAsync(owner, businessId, "developer");

        using HttpClient client = _auth.Client(owner.SessionToken);
        using HttpResponseMessage response = await client.GetAsync(new Uri($"/v1/businesses/{businessId}/members", UriKind.Relative), Ct);
        JsonElement members = await response.ShouldHaveStatusAsync(HttpStatusCode.OK);

        members.EnumerateArray().Select(m => (m.GetProperty("userId").GetGuid(), m.GetProperty("role").GetString()))
            .ShouldBe([(owner.UserId, "owner"), (developer.UserId, "developer")], ignoreOrder: true);
    }

    [Fact]
    public async Task Invitation_CanOnlyBeAcceptedOnceByTheInvitedEmail()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        string invitedEmail = AuthFlow.NewEmail("invitee");

        using (HttpResponseMessage invite = await _merchants.InviteAsync(owner, businessId, invitedEmail, "finance"))
        {
            await invite.ShouldHaveStatusAsync(HttpStatusCode.Created);
        }

        string token = _factory.Emails.LatestToken(invitedEmail, "merchants.invitation");

        TestUser someoneElse = await _auth.CreateUserAsync();
        using (HttpResponseMessage mismatch = await _merchants.AcceptAsync(someoneElse, token))
        {
            await mismatch.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "merchants.invitation_email_mismatch");
        }

        TestUser invitee = await _auth.CreateUserAsync(invitedEmail);
        using (HttpResponseMessage accepted = await _merchants.AcceptAsync(invitee, token))
        {
            (await accepted.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("role").GetString().ShouldBe("finance");
        }

        using HttpResponseMessage reused = await _merchants.AcceptAsync(invitee, token);
        await reused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "merchants.invitation_invalid");
    }

    [Fact]
    public async Task Admins_CannotGrantOrRemoveOwnership()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser admin = await _merchants.AddMemberAsync(owner, businessId, "admin");
        TestUser viewer = await _merchants.AddMemberAsync(owner, businessId, "viewer");

        using (HttpResponseMessage inviteOwner = await _merchants.InviteAsync(admin, businessId, AuthFlow.NewEmail(), "owner"))
        {
            await inviteOwner.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "merchants.owner_only");
        }

        using (HttpResponseMessage promote = await ChangeRoleAsync(admin, businessId, viewer.UserId, "owner"))
        {
            await promote.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "merchants.owner_only");
        }

        using (HttpResponseMessage demoteOwner = await ChangeRoleAsync(admin, businessId, owner.UserId, "viewer"))
        {
            await demoteOwner.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "merchants.owner_only");
        }

        using HttpResponseMessage allowed = await ChangeRoleAsync(admin, businessId, viewer.UserId, "finance");
        await allowed.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task LastOwner_CannotBeDemotedOrRemoved()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        using (HttpResponseMessage demote = await ChangeRoleAsync(owner, businessId, owner.UserId, "admin"))
        {
            await demote.ShouldBeProblemAsync(HttpStatusCode.Conflict, "merchants.last_owner");
        }

        using HttpClient client = _auth.Client(owner.SessionToken);
        using (HttpResponseMessage remove = await client.DeleteAsync(new Uri($"/v1/businesses/{businessId}/members/{owner.UserId}", UriKind.Relative), Ct))
        {
            await remove.ShouldBeProblemAsync(HttpStatusCode.Conflict, "merchants.last_owner");
        }

        TestUser coOwner = await _merchants.AddMemberAsync(owner, businessId, "owner");
        using HttpResponseMessage nowAllowed = await ChangeRoleAsync(coOwner, businessId, owner.UserId, "admin");
        await nowAllowed.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ConcurrentOwnerDemotions_NeverLeaveTheBusinessWithoutAnOwner()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        TestUser coOwner = await _merchants.AddMemberAsync(owner, businessId, "owner");

        HttpResponseMessage[] responses = await Task.WhenAll(
            ChangeRoleAsync(owner, businessId, coOwner.UserId, "admin"),
            ChangeRoleAsync(coOwner, businessId, owner.UserId, "admin"));

        try
        {
            responses.Count(r => r.StatusCode == HttpStatusCode.NoContent).ShouldBe(1);
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }

        using HttpClient client = _auth.Client(owner.SessionToken);
        using HttpResponseMessage members = await client.GetAsync(new Uri($"/v1/businesses/{businessId}/members", UriKind.Relative), Ct);
        (await members.ShouldHaveStatusAsync(HttpStatusCode.OK)).EnumerateArray().Count(m => m.GetProperty("role").GetString() == "owner").ShouldBe(1);
    }
}
