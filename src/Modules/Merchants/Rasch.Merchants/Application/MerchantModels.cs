using Rasch.Merchants.Contracts;

namespace Rasch.Merchants.Application;

public sealed record CreateBusinessRequest(string LegalName, string? TradingName, BusinessType? Type, string CountryCode);

/// <param name="Role">The caller's role in the business.</param>
public sealed record BusinessDto(
    Guid Id,
    string LegalName,
    string? TradingName,
    BusinessType Type,
    string CountryCode,
    string SettlementCurrency,
    BusinessStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ActivatedAt,
    string? Role);

public sealed record MemberDto(Guid UserId, string? Email, string? DisplayName, string Role, DateTimeOffset JoinedAt);

public sealed record InviteMemberRequest(string Email, string Role);

public sealed record InvitationDto(Guid Id, string Email, string Role, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

public sealed record AcceptInvitationRequest(string Token);

public sealed record ChangeMemberRoleRequest(string Role);

/// <param name="OwnershipPercentage">Beneficial ownership, 0–100. Not a monetary amount.</param>
public sealed record KybDirectorDto(string FullName, string Role, decimal? OwnershipPercentage);

public sealed record UpdateKybRequest(string? RegistrationNumber, string? TaxId, string? RegisteredAddress, IReadOnlyList<KybDirectorDto>? Directors);

public sealed record KybCheckDto(string CheckType, string Provider, string Outcome, string? ProviderReference, string Summary, DateTimeOffset CreatedAt);

public sealed record KybCaseDto(
    Guid Id,
    Guid BusinessId,
    KybCaseStatus Status,
    string? RegistrationNumber,
    string? TaxId,
    string? RegisteredAddress,
    IReadOnlyList<KybDirectorDto> Directors,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    IReadOnlyList<KybCheckDto> Checks);

public sealed record KybCaseSummaryDto(Guid Id, Guid BusinessId, string LegalName, string CountryCode, KybCaseStatus Status, DateTimeOffset? SubmittedAt);

public sealed record KybDecisionRequest(KybDecision? Decision, string? Note);
