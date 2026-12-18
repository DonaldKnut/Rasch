using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Rasch.IntegrationTests.Infrastructure;

/// <summary>Business, team and verification steps over the public API.</summary>
internal sealed class MerchantFlow
{
    private readonly RaschApiFactory _factory;
    private readonly AuthFlow _auth;

    public MerchantFlow(RaschApiFactory factory)
    {
        _factory = factory;
        _auth = new AuthFlow(factory);
    }

    public AuthFlow Auth => _auth;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<Guid> CreateBusinessAsync(TestUser owner, string country = "NG")
    {
        using HttpClient client = _auth.Client(owner.SessionToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/businesses",
            new { legalName = $"Test Business {Guid.NewGuid():N}", tradingName = "Test", type = "LimitedCompany", countryCode = country },
            Ct);
        JsonElement body = await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        return body.GetProperty("id").GetGuid();
    }

    public async Task<HttpResponseMessage> InviteAsync(TestUser inviter, Guid businessId, string email, string role)
    {
        using HttpClient client = _auth.Client(inviter.SessionToken);
        return await client.PostAsJsonAsync($"/v1/businesses/{businessId}/invitations", new { email, role }, Ct);
    }

    public async Task<HttpResponseMessage> AcceptAsync(TestUser user, string token)
    {
        using HttpClient client = _auth.Client(user.SessionToken);
        return await client.PostAsJsonAsync("/v1/invitations/accept", new { token }, Ct);
    }

    /// <summary>Creates a new user and brings them into the business with <paramref name="role"/> via an invitation.</summary>
    public async Task<TestUser> AddMemberAsync(TestUser owner, Guid businessId, string role)
    {
        string email = AuthFlow.NewEmail(role);
        using (HttpResponseMessage invite = await InviteAsync(owner, businessId, email, role))
        {
            await invite.ShouldHaveStatusAsync(HttpStatusCode.Created);
        }

        TestUser member = await _auth.CreateUserAsync(email);
        using HttpResponseMessage accept = await AcceptAsync(member, _factory.Emails.LatestToken(email, "merchants.invitation"));
        await accept.ShouldHaveStatusAsync(HttpStatusCode.OK);
        return member;
    }

    public async Task<HttpResponseMessage> UpdateKybAsync(TestUser user, Guid businessId, string registrationNumber = "RC123456", string taxId = "TIN123456")
    {
        using HttpClient client = _auth.Client(user.SessionToken);
        return await client.PutAsJsonAsync(
            $"/v1/businesses/{businessId}/kyb",
            new
            {
                registrationNumber,
                taxId,
                registeredAddress = "1 Marina, Lagos Island, Lagos",
                directors = new[] { new { fullName = "Adaobi Okafor", role = "Director", ownershipPercentage = 60m } },
            },
            Ct);
    }

    public async Task<HttpResponseMessage> SubmitKybAsync(TestUser user, Guid businessId)
    {
        using HttpClient client = _auth.Client(user.SessionToken);
        return await client.PostAsync(new Uri($"/v1/businesses/{businessId}/kyb/submit", UriKind.Relative), null, Ct);
    }

    /// <returns>The KYB case id, now InReview.</returns>
    public async Task<Guid> SubmitCompleteKybAsync(TestUser owner, Guid businessId, string registrationNumber = "RC123456")
    {
        using (HttpResponseMessage update = await UpdateKybAsync(owner, businessId, registrationNumber))
        {
            await update.ShouldHaveStatusAsync(HttpStatusCode.OK);
        }

        using HttpResponseMessage submit = await SubmitKybAsync(owner, businessId);
        JsonElement body = await submit.ShouldHaveStatusAsync(HttpStatusCode.OK);
        body.GetProperty("status").GetString().ShouldBe("InReview");
        return body.GetProperty("id").GetGuid();
    }

    public async Task<HttpResponseMessage> DecideAsync(TestUser reviewer, Guid caseId, string decision, string? note = null)
    {
        using HttpClient client = _auth.Client(reviewer.SessionToken);
        return await client.PostAsJsonAsync($"/v1/platform/kyb-cases/{caseId}/decision", new { decision, note }, Ct);
    }

    /// <summary>Takes a business from Onboarding to Active through the real verification flow.</summary>
    public async Task ActivateAsync(TestUser owner, Guid businessId)
    {
        Guid caseId = await SubmitCompleteKybAsync(owner, businessId);
        TestUser officer = await GetComplianceOfficerAsync();
        using HttpResponseMessage decision = await DecideAsync(officer, caseId, "Approve");
        await decision.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    public async Task<TestUser> GetPlatformAdminAsync()
    {
        await _factory.StaffLock.WaitAsync(Ct);
        try
        {
            _factory.PlatformAdmin ??= await _auth.CreateUserAsync(RaschApiFactory.BootstrapAdminEmail);
            return _factory.PlatformAdmin;
        }
        finally
        {
            _factory.StaffLock.Release();
        }
    }

    public async Task<TestUser> GetComplianceOfficerAsync()
    {
        TestUser admin = await GetPlatformAdminAsync();
        await _factory.StaffLock.WaitAsync(Ct);
        try
        {
            if (_factory.ComplianceOfficer is null)
            {
                TestUser officer = await _auth.CreateUserAsync(AuthFlow.NewEmail("compliance"));
                using HttpClient client = _auth.Client(admin.SessionToken);
                using HttpResponseMessage response = await client.PutAsJsonAsync(
                    $"/v1/platform/users/{officer.UserId}/platform-role", new { role = "compliance_officer" }, Ct);
                await response.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
                _factory.ComplianceOfficer = officer;
            }

            return _factory.ComplianceOfficer;
        }
        finally
        {
            _factory.StaffLock.Release();
        }
    }

    public static WebApplicationFactory<Program> ProductionHost(RaschApiFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Platform:Environment", "Production"));
}
