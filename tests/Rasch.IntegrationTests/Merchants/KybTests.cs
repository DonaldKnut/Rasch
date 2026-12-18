using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Shouldly;

namespace Rasch.IntegrationTests.Merchants;

[Collection(ApiTestGroup.Name)]
public sealed class KybTests
{
    private readonly RaschApiFactory _factory;
    private readonly MerchantFlow _merchants;
    private readonly AuthFlow _auth;

    public KybTests(RaschApiFactory factory)
    {
        _factory = factory;
        _merchants = new MerchantFlow(factory);
        _auth = _merchants.Auth;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Result<LedgerAccountDto>> FindLedgerAccountAsync(string code)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILedger>().GetAccountByCodeAsync(code, Ct);
    }

    [Fact]
    public async Task Submit_RequiresCompleteDetails()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);

        using HttpResponseMessage response = await _merchants.SubmitKybAsync(owner, businessId);
        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "merchants.kyb_incomplete");
    }

    [Fact]
    public async Task Approval_ActivatesTheBusinessAndOpensItsLedgerAccounts()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        Guid caseId = await _merchants.SubmitCompleteKybAsync(owner, businessId);

        using (HttpResponseMessage locked = await _merchants.UpdateKybAsync(owner, businessId))
        {
            await locked.ShouldBeProblemAsync(HttpStatusCode.Conflict, "merchants.kyb_not_editable");
        }

        TestUser officer = await _merchants.GetComplianceOfficerAsync();
        using HttpClient officerClient = _auth.Client(officer.SessionToken);
        using (HttpResponseMessage queue = await officerClient.GetAsync(new Uri("/v1/platform/kyb-cases?status=InReview", UriKind.Relative), Ct))
        {
            (await queue.ShouldHaveStatusAsync(HttpStatusCode.OK)).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldContain(caseId);
        }

        using (HttpResponseMessage detail = await officerClient.GetAsync(new Uri($"/v1/platform/kyb-cases/{caseId}", UriKind.Relative), Ct))
        {
            JsonElement checks = (await detail.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("checks");
            checks.GetArrayLength().ShouldBe(2);
            checks.EnumerateArray().ShouldAllBe(c => c.GetProperty("outcome").GetString() == "Passed");
        }

        using (HttpResponseMessage decision = await _merchants.DecideAsync(officer, caseId, "Approve"))
        {
            (await decision.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("status").GetString().ShouldBe("Approved");
        }

        using HttpClient ownerClient = _auth.Client(owner.SessionToken);
        using (HttpResponseMessage business = await ownerClient.GetAsync(new Uri($"/v1/businesses/{businessId}", UriKind.Relative), Ct))
        {
            (await business.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("status").GetString().ShouldBe("Active");
        }

        foreach (string code in new[]
        {
            LedgerAccountCodes.MerchantPending(businessId.ToString("N"), Currency.NGN),
            LedgerAccountCodes.MerchantAvailable(businessId.ToString("N"), Currency.NGN),
            LedgerAccountCodes.MerchantReserve(businessId.ToString("N"), Currency.NGN),
        })
        {
            Result<LedgerAccountDto> account = await FindLedgerAccountAsync(code);
            account.IsSuccess.ShouldBeTrue(code);
            account.Value.OwnerId.ShouldBe(businessId.ToString());
            account.Value.Type.ShouldBe(AccountType.Liability);
        }

        using HttpResponseMessage again = await _merchants.DecideAsync(officer, caseId, "Reject", "second thoughts");
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "merchants.kyb_not_in_review");
    }

    [Fact]
    public async Task Approval_IsSafeToRetryWhenLedgerAccountsAlreadyExist()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        Guid caseId = await _merchants.SubmitCompleteKybAsync(owner, businessId);

        await using (AsyncServiceScope scope = _factory.Services.CreateAsyncScope())
        {
            Result<LedgerAccountDto> preOpened = await scope.ServiceProvider.GetRequiredService<ILedger>().OpenAccountAsync(
                new OpenAccountRequest(
                    LedgerAccountCodes.MerchantAvailable(businessId.ToString("N"), Currency.NGN),
                    "Opened by an earlier, interrupted approval",
                    AccountType.Liability,
                    Currency.NGN,
                    "business",
                    businessId.ToString()),
                Ct);
            preOpened.IsSuccess.ShouldBeTrue();
        }

        TestUser officer = await _merchants.GetComplianceOfficerAsync();
        using HttpResponseMessage decision = await _merchants.DecideAsync(officer, caseId, "Approve");
        await decision.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task InformationRequest_ReopensTheCaseForTheMerchant()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        Guid caseId = await _merchants.SubmitCompleteKybAsync(owner, businessId);
        TestUser officer = await _merchants.GetComplianceOfficerAsync();

        using (HttpResponseMessage noNote = await _merchants.DecideAsync(officer, caseId, "RequestInformation"))
        {
            await noNote.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "merchants.invalid_request");
        }

        using (HttpResponseMessage request = await _merchants.DecideAsync(officer, caseId, "RequestInformation", "Please provide your current registered address."))
        {
            (await request.ShouldHaveStatusAsync(HttpStatusCode.OK)).GetProperty("status").GetString().ShouldBe("InformationRequested");
        }

        Guid resubmitted = await _merchants.SubmitCompleteKybAsync(owner, businessId);
        resubmitted.ShouldBe(caseId);
    }

    [Fact]
    public async Task ApprovingDespiteFailedChecks_RequiresAJustification()
    {
        TestUser owner = await _auth.CreateUserAsync();
        Guid businessId = await _merchants.CreateBusinessAsync(owner);
        Guid caseId = await _merchants.SubmitCompleteKybAsync(owner, businessId, registrationNumber: "RC120000");
        TestUser officer = await _merchants.GetComplianceOfficerAsync();

        using (HttpResponseMessage bare = await _merchants.DecideAsync(officer, caseId, "Approve"))
        {
            await bare.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "merchants.invalid_request");
        }

        using HttpResponseMessage justified = await _merchants.DecideAsync(
            officer, caseId, "Approve", "Registry outage; certificate of incorporation verified manually.");
        await justified.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reviewers_CannotDecideCasesForTheirOwnBusiness()
    {
        TestUser officer = await _merchants.GetComplianceOfficerAsync();
        Guid ownBusiness = await _merchants.CreateBusinessAsync(officer);
        Guid caseId = await _merchants.SubmitCompleteKybAsync(officer, ownBusiness);

        using HttpResponseMessage response = await _merchants.DecideAsync(officer, caseId, "Approve");
        await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "merchants.reviewer_conflict");
    }

    [Fact]
    public async Task ReviewQueue_IsStaffOnly()
    {
        TestUser merchant = await _auth.CreateUserAsync();
        TestUser admin = await _merchants.GetPlatformAdminAsync();

        foreach (TestUser user in new[] { merchant, admin })
        {
            using HttpClient client = _auth.Client(user.SessionToken);
            using HttpResponseMessage response = await client.GetAsync(new Uri("/v1/platform/kyb-cases", UriKind.Relative), Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, user.Email);
        }
    }
}
