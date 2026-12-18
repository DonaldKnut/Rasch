using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Context;
using Rasch.Ledger.Contracts;
using Rasch.Merchants.Contracts;
using Rasch.Merchants.Domain;
using Rasch.Merchants.Persistence;
using Rasch.Merchants.Verification;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Merchants.Application;

/// <summary>
/// Business verification. Automated checks are evidence only: a human with <c>platform.kyb.review</c>, who is not a
/// member of the business, makes every decision. Approval opens the business's ledger accounts and activates it.
/// </summary>
internal sealed class KybService
{
    private const int MaxDirectors = 20;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly MerchantsDbContext _db;
    private readonly IKybVerificationProvider _provider;
    private readonly ILedger _ledger;
    private readonly TimeProvider _timeProvider;
    private readonly IRequestContext _request;

    public KybService(MerchantsDbContext db, IKybVerificationProvider provider, ILedger ledger, TimeProvider timeProvider, IRequestContext request)
    {
        _db = db;
        _provider = provider;
        _ledger = ledger;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<Result<KybCaseDto>> GetForBusinessAsync(Guid businessId, CancellationToken cancellationToken)
    {
        KybCase? kybCase = await _db.KybCases.AsNoTracking().SingleOrDefaultAsync(c => c.BusinessId == businessId, cancellationToken);
        return kybCase is null
            ? Result.Failure<KybCaseDto>(MerchantErrors.BusinessNotFound(businessId))
            : Result.Success(await ToDtoAsync(kybCase, cancellationToken));
    }

    public async Task<Result<KybCaseDto>> UpdateAsync(Guid businessId, UpdateKybRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result validation = Validate(request);
        if (validation.IsFailure)
        {
            return Result.Failure<KybCaseDto>(validation.Error!);
        }

        KybCase? kybCase = await _db.KybCases.SingleOrDefaultAsync(c => c.BusinessId == businessId, cancellationToken);
        if (kybCase is null)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.BusinessNotFound(businessId));
        }

        if (!kybCase.IsEditable)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.KybNotEditable(kybCase.Status));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<KybDirectorDto> directors = request.Directors ?? [];
        kybCase.UpdateDetails(
            Clean(request.RegistrationNumber),
            Clean(request.TaxId),
            Clean(request.RegisteredAddress),
            JsonSerializer.Serialize(directors.Select(d => d with { FullName = d.FullName.Trim(), Role = d.Role.Trim() }), JsonOptions),
            now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.kyb.updated", AuditOutcome.Success, now, "kyb_case", kybCase.Id.ToString(),
            new Dictionary<string, string?> { ["business_id"] = businessId.ToString() }));

        Result saved = await SaveCaseAsync(kybCase, cancellationToken);
        return saved.IsFailure ? Result.Failure<KybCaseDto>(saved.Error!) : Result.Success(await ToDtoAsync(kybCase, cancellationToken));
    }

    public async Task<Result<KybCaseDto>> SubmitAsync(Guid businessId, Guid userId, CancellationToken cancellationToken)
    {
        KybCase? kybCase = await _db.KybCases.SingleOrDefaultAsync(c => c.BusinessId == businessId, cancellationToken);
        Business? business = await _db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);
        if (kybCase is null || business is null)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.BusinessNotFound(businessId));
        }

        if (!kybCase.IsEditable)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.KybNotEditable(kybCase.Status));
        }

        if (!kybCase.HasRequiredDetails)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.KybIncomplete(
                "Registration number, tax ID, registered address and at least one director are required."));
        }

        IReadOnlyList<KybCheckResult> results = await _provider.RunChecksAsync(
            new KybVerificationSubject(businessId, business.LegalName, business.CountryCode, kybCase.RegistrationNumber!, kybCase.TaxId!),
            cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        foreach (KybCheckResult result in results)
        {
            _db.KybChecks.Add(KybCheck.Record(kybCase.Id, result.CheckType, _provider.Name, result.Outcome, result.ProviderReference, result.Summary, now));
        }

        kybCase.Submit(userId, now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.kyb.submitted", AuditOutcome.Success, now, "kyb_case", kybCase.Id.ToString(),
            new Dictionary<string, string?>
            {
                ["business_id"] = businessId.ToString(),
                ["checks_failed"] = results.Count(r => r.Outcome != KybCheckOutcome.Passed).ToString(System.Globalization.CultureInfo.InvariantCulture),
            }));

        Result saved = await SaveCaseAsync(kybCase, cancellationToken);
        return saved.IsFailure ? Result.Failure<KybCaseDto>(saved.Error!) : Result.Success(await ToDtoAsync(kybCase, cancellationToken));
    }

    public async Task<IReadOnlyList<KybCaseSummaryDto>> ListForReviewAsync(KybCaseStatus? status, CancellationToken cancellationToken)
    {
        KybCaseStatus filter = status ?? KybCaseStatus.InReview;
        return await (
            from kybCase in _db.KybCases.AsNoTracking()
            join business in _db.Businesses.AsNoTracking() on kybCase.BusinessId equals business.Id
            where kybCase.Status == filter
            orderby kybCase.SubmittedAt
            select new KybCaseSummaryDto(kybCase.Id, business.Id, business.LegalName, business.CountryCode, kybCase.Status, kybCase.SubmittedAt))
            .Take(200)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<KybCaseDto>> GetCaseAsync(Guid caseId, CancellationToken cancellationToken)
    {
        KybCase? kybCase = await _db.KybCases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == caseId, cancellationToken);
        return kybCase is null
            ? Result.Failure<KybCaseDto>(MerchantErrors.KybCaseNotFound(caseId))
            : Result.Success(await ToDtoAsync(kybCase, cancellationToken));
    }

    public async Task<Result<KybCaseDto>> DecideAsync(Guid caseId, Guid reviewerId, KybDecisionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Decision is not { } decision || !Enum.IsDefined(decision))
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.InvalidRequest("A valid decision is required."));
        }

        string? note = Clean(request.Note);
        if (note is { Length: > 1000 })
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.InvalidRequest("Note must be at most 1000 characters."));
        }

        KybCase? kybCase = await _db.KybCases.SingleOrDefaultAsync(c => c.Id == caseId, cancellationToken);
        if (kybCase is null)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.KybCaseNotFound(caseId));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (await _db.Memberships.AnyAsync(m => m.BusinessId == kybCase.BusinessId && m.UserId == reviewerId, cancellationToken))
        {
            _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.kyb.decision_denied", AuditOutcome.Denied, now, "kyb_case", kybCase.Id.ToString(),
                new Dictionary<string, string?> { ["reason"] = "reviewer_is_member" }));
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<KybCaseDto>(MerchantErrors.ReviewerConflict);
        }

        if (kybCase.Status != KybCaseStatus.InReview)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.KybNotInReview(kybCase.Status));
        }

        bool anyCheckFailed = await _db.KybChecks.AnyAsync(c => c.CaseId == kybCase.Id && c.Outcome != KybCheckOutcome.Passed, cancellationToken);
        bool noteRequired = decision != KybDecision.Approve || anyCheckFailed;
        if (noteRequired && note is null)
        {
            return Result.Failure<KybCaseDto>(MerchantErrors.InvalidRequest(decision == KybDecision.Approve
                ? "Approving a case with failed or inconclusive checks requires a note explaining why."
                : "A note for the business is required."));
        }

        Business business = await _db.Businesses.SingleAsync(b => b.Id == kybCase.BusinessId, cancellationToken);
        if (decision == KybDecision.Approve)
        {
            // Ledger accounts live in another module's database transaction, so opening them is idempotent and happens
            // first: if anything below fails, a retried approval finds the accounts already open.
            Result opened = await OpenLedgerAccountsAsync(business, cancellationToken);
            if (opened.IsFailure)
            {
                return Result.Failure<KybCaseDto>(opened.Error!);
            }

            business.Activate(now);
        }

        kybCase.Decide(decision, reviewerId, note, now);
        _db.AuditEntries.Add(AuditEntry.Create(_request, "merchants.kyb.decided", AuditOutcome.Success, now, "kyb_case", kybCase.Id.ToString(),
            new Dictionary<string, string?>
            {
                ["business_id"] = business.Id.ToString(),
                ["decision"] = decision.ToString(),
                ["overrode_failed_checks"] = (decision == KybDecision.Approve && anyCheckFailed) ? "true" : "false",
            }));

        Result saved = await SaveCaseAsync(kybCase, cancellationToken);
        return saved.IsFailure ? Result.Failure<KybCaseDto>(saved.Error!) : Result.Success(await ToDtoAsync(kybCase, cancellationToken));
    }

    private async Task<Result> OpenLedgerAccountsAsync(Business business, CancellationToken cancellationToken)
    {
        Currency currency = business.SettlementCurrency;
        string merchantId = business.Id.ToString("N");
        (string Code, string Bucket)[] accounts =
        [
            (LedgerAccountCodes.MerchantPending(merchantId, currency), "pending"),
            (LedgerAccountCodes.MerchantAvailable(merchantId, currency), "available"),
            (LedgerAccountCodes.MerchantReserve(merchantId, currency), "reserve"),
        ];

        foreach ((string code, string bucket) in accounts)
        {
            Result<LedgerAccountDto> opened = await _ledger.OpenAccountAsync(
                new OpenAccountRequest(code, $"{business.LegalName} {bucket} ({currency.Code})", AccountType.Liability, currency, "business", business.Id.ToString()),
                cancellationToken);

            if (opened.IsSuccess)
            {
                continue;
            }

            if (opened.Error!.Code != LedgerErrorCodes.AccountCodeTaken)
            {
                return Result.Failure(opened.Error!);
            }

            Result<LedgerAccountDto> existing = await _ledger.GetAccountByCodeAsync(code, cancellationToken);
            if (existing.IsFailure || existing.Value.OwnerId != business.Id.ToString())
            {
                throw new InvalidOperationException($"Ledger account {code} exists but is not owned by business {business.Id}.");
            }
        }

        return Result.Success();
    }

    private async Task<Result> SaveCaseAsync(KybCase kybCase, CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            KybCaseStatus current = await _db.KybCases.AsNoTracking()
                .Where(c => c.Id == kybCase.Id)
                .Select(c => c.Status)
                .SingleAsync(cancellationToken);
            return Result.Failure(MerchantErrors.KybNotEditable(current));
        }
    }

    private static Result Validate(UpdateKybRequest request)
    {
        if (Clean(request.RegistrationNumber) is { Length: > 50 } || Clean(request.TaxId) is { Length: > 50 })
        {
            return Result.Failure(MerchantErrors.InvalidRequest("Registration number and tax ID must be at most 50 characters."));
        }

        if (Clean(request.RegisteredAddress) is { Length: > 500 })
        {
            return Result.Failure(MerchantErrors.InvalidRequest("Registered address must be at most 500 characters."));
        }

        IReadOnlyList<KybDirectorDto> directors = request.Directors ?? [];
        if (directors.Count > MaxDirectors)
        {
            return Result.Failure(MerchantErrors.InvalidRequest($"At most {MaxDirectors} directors can be listed."));
        }

        foreach (KybDirectorDto director in directors)
        {
            if (director is null
                || string.IsNullOrWhiteSpace(director.FullName) || director.FullName.Trim().Length > 200
                || string.IsNullOrWhiteSpace(director.Role) || director.Role.Trim().Length > 100
                || director.OwnershipPercentage is < 0 or > 100)
            {
                return Result.Failure(MerchantErrors.InvalidRequest(
                    "Each director needs a name (max 200), a role (max 100) and an optional ownership percentage between 0 and 100."));
            }
        }

        decimal totalOwnership = directors.Sum(d => d.OwnershipPercentage ?? 0m);
        return totalOwnership > 100m
            ? Result.Failure(MerchantErrors.InvalidRequest("Total ownership cannot exceed 100%."))
            : Result.Success();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<KybCaseDto> ToDtoAsync(KybCase kybCase, CancellationToken cancellationToken)
    {
        List<KybCheck> checks = await _db.KybChecks.AsNoTracking()
            .Where(c => c.CaseId == kybCase.Id)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

        return new KybCaseDto(
            kybCase.Id,
            kybCase.BusinessId,
            kybCase.Status,
            kybCase.RegistrationNumber,
            kybCase.TaxId,
            kybCase.RegisteredAddress,
            JsonSerializer.Deserialize<List<KybDirectorDto>>(kybCase.DirectorsJson, JsonOptions) ?? [],
            kybCase.SubmittedAt,
            kybCase.DecidedAt,
            kybCase.DecisionNote,
            checks.Select(c => new KybCheckDto(c.CheckType, c.Provider, c.Outcome.ToString(), c.ProviderReference, c.Summary, c.CreatedAt)).ToList());
    }
}
