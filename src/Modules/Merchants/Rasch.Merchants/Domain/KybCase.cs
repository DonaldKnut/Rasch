using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Domain;

namespace Rasch.Merchants.Domain;

internal enum KybCheckOutcome
{
    Passed = 1,
    Failed = 2,
    Inconclusive = 3,
}

/// <summary>
/// Know-your-business case for one business. Merchants edit it while Draft or InformationRequested; submission runs
/// provider checks and moves it to InReview, where only platform compliance staff can decide it.
/// </summary>
internal sealed class KybCase : AggregateRoot<Guid>
{
    private KybCase()
        : base(Guid.Empty)
    {
        DirectorsJson = "[]";
    }

    public Guid BusinessId { get; private set; }

    public KybCaseStatus Status { get; private set; }

    public string? RegistrationNumber { get; private set; }

    public string? TaxId { get; private set; }

    public string? RegisteredAddress { get; private set; }

    /// <summary>Directors and beneficial owners as a JSON array (names, roles, ownership); never identity document numbers.</summary>
    public string DirectorsJson { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public Guid? SubmittedByUserId { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public Guid? ReviewerUserId { get; private set; }

    public string? DecisionNote { get; private set; }

    public bool IsEditable => Status is KybCaseStatus.Draft or KybCaseStatus.InformationRequested;

    public static KybCase Open(Guid businessId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        BusinessId = businessId,
        Status = KybCaseStatus.Draft,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void UpdateDetails(string? registrationNumber, string? taxId, string? registeredAddress, string directorsJson, DateTimeOffset now)
    {
        EnsureEditable();
        RegistrationNumber = registrationNumber;
        TaxId = taxId;
        RegisteredAddress = registeredAddress;
        DirectorsJson = directorsJson;
        UpdatedAt = now;
    }

    public bool HasRequiredDetails =>
        !string.IsNullOrWhiteSpace(RegistrationNumber)
        && !string.IsNullOrWhiteSpace(TaxId)
        && !string.IsNullOrWhiteSpace(RegisteredAddress)
        && DirectorsJson != "[]";

    public void Submit(Guid userId, DateTimeOffset now)
    {
        EnsureEditable();
        Status = KybCaseStatus.InReview;
        SubmittedAt = now;
        SubmittedByUserId = userId;
        DecisionNote = null;
        UpdatedAt = now;
        Raise(new KybCaseSubmitted(Id, BusinessId, now));
    }

    public void Decide(KybDecision decision, Guid reviewerId, string? note, DateTimeOffset now)
    {
        if (Status != KybCaseStatus.InReview)
        {
            throw new InvalidOperationException($"Case {Id} is {Status}, not InReview.");
        }

        Status = decision switch
        {
            KybDecision.Approve => KybCaseStatus.Approved,
            KybDecision.Reject => KybCaseStatus.Rejected,
            KybDecision.RequestInformation => KybCaseStatus.InformationRequested,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, "Unknown decision."),
        };
        ReviewerUserId = reviewerId;
        DecisionNote = note;
        DecidedAt = now;
        UpdatedAt = now;
        Raise(new KybCaseDecided(Id, BusinessId, decision, now));
    }

    private void EnsureEditable()
    {
        if (!IsEditable)
        {
            throw new InvalidOperationException($"Case {Id} is {Status} and cannot be edited.");
        }
    }
}

/// <summary>Result of one automated verification check, kept as evidence for the reviewer.</summary>
internal sealed class KybCheck : Entity<Guid>
{
    private KybCheck()
        : base(Guid.Empty)
    {
        CheckType = string.Empty;
        Provider = string.Empty;
        Summary = string.Empty;
    }

    public Guid CaseId { get; private set; }

    public string CheckType { get; private set; }

    public string Provider { get; private set; }

    public KybCheckOutcome Outcome { get; private set; }

    public string? ProviderReference { get; private set; }

    public string Summary { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static KybCheck Record(Guid caseId, string checkType, string provider, KybCheckOutcome outcome, string? providerReference, string summary, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        CaseId = caseId,
        CheckType = checkType,
        Provider = provider,
        Outcome = outcome,
        ProviderReference = providerReference,
        Summary = summary.Length > 500 ? summary[..500] : summary,
        CreatedAt = now,
    };
}
