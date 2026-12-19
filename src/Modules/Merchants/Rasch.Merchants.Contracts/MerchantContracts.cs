using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Merchants.Contracts;

public enum BusinessStatus
{
    /// <summary>Can use the sandbox; cannot receive live credentials.</summary>
    Onboarding = 1,

    /// <summary>Passed verification; may operate live.</summary>
    Active = 2,

    Suspended = 3,
}

public enum BusinessType
{
    SoleProprietorship = 1,
    Partnership = 2,
    LimitedCompany = 3,
    PublicCompany = 4,
    NonProfit = 5,
}

public enum KybCaseStatus
{
    Draft = 1,
    InReview = 2,
    InformationRequested = 3,
    Approved = 4,
    Rejected = 5,
}

public enum KybDecision
{
    Approve = 1,
    Reject = 2,
    RequestInformation = 3,
}

/// <param name="SettlementCurrency">The currency the business's ledger accounts are denominated in.</param>
public sealed record BusinessSummaryDto(Guid Id, string LegalName, string? TradingName, BusinessStatus Status, string CountryCode, Currency SettlementCurrency);

/// <summary>Read-only business lookups for other modules.</summary>
public interface IBusinessDirectory
{
    Task<BusinessSummaryDto?> GetBusinessAsync(Guid businessId, CancellationToken cancellationToken);

    /// <summary>The user's role in the business, or <c>null</c> if they are not a member.</summary>
    Task<string?> GetMemberRoleAsync(Guid businessId, Guid userId, CancellationToken cancellationToken);
}

public sealed record BusinessCreated(Guid BusinessId, Guid OwnerUserId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record BusinessActivated(Guid BusinessId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record KybCaseSubmitted(Guid CaseId, Guid BusinessId, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record KybCaseDecided(Guid CaseId, Guid BusinessId, KybDecision Decision, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public sealed record MemberRoleChanged(Guid BusinessId, Guid UserId, string? Role, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

public static class MerchantErrorCodes
{
    public const string InvalidRequest = "merchants.invalid_request";
    public const string BusinessNotFound = "merchants.business_not_found";
    public const string MemberNotFound = "merchants.member_not_found";
    public const string AlreadyMember = "merchants.already_member";
    public const string LastOwner = "merchants.last_owner";
    public const string OwnerOnly = "merchants.owner_only";
    public const string InvitationInvalid = "merchants.invitation_invalid";
    public const string InvitationEmailMismatch = "merchants.invitation_email_mismatch";
    public const string KybNotEditable = "merchants.kyb_not_editable";
    public const string KybIncomplete = "merchants.kyb_incomplete";
    public const string KybCaseNotFound = "merchants.kyb_case_not_found";
    public const string KybNotInReview = "merchants.kyb_not_in_review";
    public const string ReviewerConflict = "merchants.reviewer_conflict";
    public const string EmailNotVerified = "merchants.email_not_verified";
}

public static class MerchantErrors
{
    public static Error InvalidRequest(string message) => Error.Validation(MerchantErrorCodes.InvalidRequest, message);

    public static Error BusinessNotFound(Guid id) => Error.NotFound(MerchantErrorCodes.BusinessNotFound, $"Business {id} does not exist.");

    public static Error MemberNotFound(Guid userId) => Error.NotFound(MerchantErrorCodes.MemberNotFound, $"User {userId} is not a member of this business.");

    public static readonly Error AlreadyMember = Error.Conflict(MerchantErrorCodes.AlreadyMember, "The user is already a member of this business.");

    public static readonly Error LastOwner = Error.Conflict(MerchantErrorCodes.LastOwner, "A business must keep at least one owner.");

    public static readonly Error OwnerOnly = Error.Forbidden(MerchantErrorCodes.OwnerOnly, "Only an owner can grant, change or remove the owner role.");

    public static readonly Error InvitationInvalid = Error.Validation(MerchantErrorCodes.InvitationInvalid, "The invitation is invalid, expired or already used.");

    public static readonly Error InvitationEmailMismatch =
        Error.Forbidden(MerchantErrorCodes.InvitationEmailMismatch, "This invitation was sent to a different email address.");

    public static Error KybNotEditable(KybCaseStatus status) =>
        Error.Conflict(MerchantErrorCodes.KybNotEditable, $"The verification case is {status} and cannot be changed.");

    public static Error KybIncomplete(string message) => Error.Validation(MerchantErrorCodes.KybIncomplete, message);

    public static Error KybCaseNotFound(Guid id) => Error.NotFound(MerchantErrorCodes.KybCaseNotFound, $"Verification case {id} does not exist.");

    public static Error KybNotInReview(KybCaseStatus status) =>
        Error.Conflict(MerchantErrorCodes.KybNotInReview, $"The verification case is {status}, not InReview.");

    public static readonly Error ReviewerConflict =
        Error.Forbidden(MerchantErrorCodes.ReviewerConflict, "Reviewers cannot decide cases for businesses they belong to.");

    public static readonly Error EmailNotVerified = Error.Forbidden(MerchantErrorCodes.EmailNotVerified, "Verify your email address first.");
}
