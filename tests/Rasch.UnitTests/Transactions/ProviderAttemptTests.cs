using Rasch.SharedKernel.Monetary;
using Rasch.Transactions.Application;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Shouldly;

namespace Rasch.UnitTests.Transactions;

public sealed class ProviderAttemptTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Apply_LocksInFinalOutcome_AndRejectsContradiction()
    {
        ProviderAttempt attempt = ProviderAttempt.Start(Guid.NewGuid(), 1, "sandbox", Now);

        attempt.Apply(ProviderOutcome.Succeeded, "sbx_1", null, null, Now).ShouldBeTrue();
        attempt.Status.ShouldBe(ProviderAttemptStatus.Succeeded);
        attempt.IsResolved.ShouldBeTrue();
        attempt.CompletedAt.ShouldBe(Now);

        // Same definitive outcome (or non-definitive noise) is accepted; a contradiction is not.
        attempt.Apply(ProviderOutcome.Succeeded, "sbx_1", null, null, Now.AddSeconds(1)).ShouldBeTrue();
        attempt.Apply(ProviderOutcome.Pending, null, null, null, Now.AddSeconds(2)).ShouldBeTrue();
        attempt.Apply(ProviderOutcome.Failed, null, "reversed", "reversed", Now.AddSeconds(3)).ShouldBeFalse();
        attempt.Status.ShouldBe(ProviderAttemptStatus.Succeeded);
        attempt.ErrorCode.ShouldBeNull();
    }

    [Fact]
    public void Apply_UnknownThenSucceeded_Resolves()
    {
        ProviderAttempt attempt = ProviderAttempt.Start(Guid.NewGuid(), 1, "sandbox", Now);

        attempt.Apply(ProviderOutcome.Unknown, null, "timeout", "timed out", Now).ShouldBeTrue();
        attempt.Status.ShouldBe(ProviderAttemptStatus.Unknown);
        attempt.IsResolved.ShouldBeFalse();
        attempt.CompletedAt.ShouldBeNull();

        attempt.Apply(ProviderOutcome.Succeeded, "sbx_ok", null, null, Now.AddMinutes(1)).ShouldBeTrue();
        attempt.Status.ShouldBe(ProviderAttemptStatus.Succeeded);
        attempt.ProviderReference.ShouldBe("sbx_ok");
        attempt.IsResolved.ShouldBeTrue();
    }

    [Fact]
    public void RecordInquiry_IncrementsCount()
    {
        ProviderAttempt attempt = ProviderAttempt.Start(Guid.NewGuid(), 1, "sandbox", Now);
        attempt.RecordInquiry(Now.AddSeconds(30));
        attempt.RecordInquiry(Now.AddSeconds(60));
        attempt.InquiryCount.ShouldBe(2);
        attempt.LastInquiryAt.ShouldBe(Now.AddSeconds(60));
    }

    [Fact]
    public void PayoutRequestHash_IsStableAndSensitiveToFields()
    {
        var amount = Money.FromMinorUnits(100, Currency.NGN);
        var destination = new PayoutDestination("058", "0123456789", "Ada");

        string first = TransactionProcessor.PayoutRequestHash(amount, "ref-1", destination, "pay rent");
        string same = TransactionProcessor.PayoutRequestHash(amount, "ref-1", destination, "pay rent");
        string differentAmount = TransactionProcessor.PayoutRequestHash(
            Money.FromMinorUnits(101, Currency.NGN), "ref-1", destination, "pay rent");
        string differentNarration = TransactionProcessor.PayoutRequestHash(amount, "ref-1", destination, "pay rent!");

        first.ShouldBe(same);
        first.ShouldNotBe(differentAmount);
        first.ShouldNotBe(differentNarration);
        first.Length.ShouldBe(64);
    }
}
