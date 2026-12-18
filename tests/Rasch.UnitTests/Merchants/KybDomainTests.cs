using Rasch.Merchants.Contracts;
using Rasch.Merchants.Domain;
using Rasch.Merchants.Verification;
using Rasch.SharedKernel.Monetary;
using Shouldly;

namespace Rasch.UnitTests.Merchants;

public sealed class KybDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Case_IsEditableOnlyWhileDraftOrInformationRequested()
    {
        var kybCase = KybCase.Open(Guid.NewGuid(), Now);
        kybCase.UpdateDetails("RC123", "TIN123", "1 Marina, Lagos", """[{"fullName":"Ada"}]""", Now);
        kybCase.HasRequiredDetails.ShouldBeTrue();

        kybCase.Submit(Guid.NewGuid(), Now);
        kybCase.Status.ShouldBe(KybCaseStatus.InReview);
        Should.Throw<InvalidOperationException>(() => kybCase.UpdateDetails(null, null, null, "[]", Now));

        kybCase.Decide(KybDecision.RequestInformation, Guid.NewGuid(), "Upload proof of address", Now);
        kybCase.IsEditable.ShouldBeTrue();

        kybCase.Submit(Guid.NewGuid(), Now);
        kybCase.Decide(KybDecision.Approve, Guid.NewGuid(), null, Now);
        kybCase.Status.ShouldBe(KybCaseStatus.Approved);
        kybCase.IsEditable.ShouldBeFalse();
    }

    [Fact]
    public void Case_CannotBeDecidedUnlessInReview()
    {
        var kybCase = KybCase.Open(Guid.NewGuid(), Now);
        Should.Throw<InvalidOperationException>(() => kybCase.Decide(KybDecision.Approve, Guid.NewGuid(), null, Now));
    }

    [Fact]
    public void Case_WithoutDirectorsIsIncomplete()
    {
        var kybCase = KybCase.Open(Guid.NewGuid(), Now);
        kybCase.UpdateDetails("RC123", "TIN123", "1 Marina, Lagos", "[]", Now);
        kybCase.HasRequiredDetails.ShouldBeFalse();
    }

    [Theory]
    [InlineData("NG", "NGN")]
    [InlineData("GH", "GHS")]
    [InlineData("KE", "KES")]
    public void SupportedCountries_MapToSettlementCurrency(string country, string currency)
    {
        SupportedCountries.TryGetSettlementCurrency(country, out Currency found).ShouldBeTrue();
        found.Code.ShouldBe(currency);
    }

    [Theory]
    [InlineData("US")]
    [InlineData("ng")]
    [InlineData(null)]
    public void SupportedCountries_RejectOthers(string? country)
    {
        SupportedCountries.TryGetSettlementCurrency(country, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task SandboxProvider_IsDeterministic()
    {
        var provider = new SandboxKybVerificationProvider();
        var passing = new KybVerificationSubject(Guid.NewGuid(), "Ada Ltd", "NG", "RC123456", "TIN123456");
        var failing = passing with { RegistrationNumber = "RC120000" };

        (await provider.RunChecksAsync(passing, CancellationToken.None)).ShouldAllBe(r => r.Outcome == KybCheckOutcome.Passed);
        (await provider.RunChecksAsync(failing, CancellationToken.None))
            .Single(r => r.CheckType == "company_registry").Outcome.ShouldBe(KybCheckOutcome.Failed);
    }
}
