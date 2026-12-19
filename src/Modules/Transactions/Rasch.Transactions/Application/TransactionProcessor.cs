using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Rasch.Infrastructure.Context;
using Rasch.Ledger.Contracts;
using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Rasch.Transactions.Persistence;
using Rasch.Transactions.Providers;

namespace Rasch.Transactions.Application;

internal sealed partial class TransactionProcessor : ITransactionProcessor
{
    private const string GeneratedReferencePrefix = "txn_";

    private readonly TransactionsDbContext _db;
    private readonly TransactionEngine _engine;
    private readonly TransactionLedger _ledger;
    private readonly FeeService _fees;
    private readonly PayoutProviderRegistry _providers;
    private readonly IBusinessDirectory _businesses;
    private readonly TimeProvider _timeProvider;
    private readonly TransactionsOptions _options;
    private readonly PlatformEnvironment _environment;

    public TransactionProcessor(
        TransactionsDbContext db,
        TransactionEngine engine,
        TransactionLedger ledger,
        FeeService fees,
        PayoutProviderRegistry providers,
        IBusinessDirectory businesses,
        TimeProvider timeProvider,
        IOptions<TransactionsOptions> options,
        IOptions<PlatformOptions> platform)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(platform);

        _db = db;
        _engine = engine;
        _ledger = ledger;
        _fees = fees;
        _providers = providers;
        _businesses = businesses;
        _timeProvider = timeProvider;
        _options = options.Value;
        _environment = platform.Value.Environment;
    }

    public async Task<Result<TransactionDto>> InitiatePayoutAsync(InitiatePayoutCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        Result valid = ValidatePayout(command);
        if (valid.IsFailure)
        {
            return Result.Failure<TransactionDto>(valid.Error!);
        }

        PayoutDestination destination = new(
            command.Destination.BankCode.Trim(),
            command.Destination.AccountNumber.Trim(),
            Clean(command.Destination.AccountName));
        string? reference = Clean(command.Reference);
        string? narration = Clean(command.Narration);

        Result<BusinessSummaryDto> business = await GetUsableBusinessAsync(command.BusinessId, command.Amount.Currency, requireActive: true, cancellationToken);
        if (business.IsFailure)
        {
            return Result.Failure<TransactionDto>(business.Error!);
        }

        if (_providers.Find(_options.PayoutProvider) is null)
        {
            return Result.Failure<TransactionDto>(TransactionErrors.NoProviderAvailable);
        }

        string requestHash = PayoutRequestHash(command.Amount, reference, destination, narration);
        Transaction? existing = await FindByIdempotencyKeyAsync(command.BusinessId, command.IdempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, requestHash);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        FeeRule rule = await _fees.GetRuleAsync(command.BusinessId, TransactionKind.Payout, command.Amount.Currency, cancellationToken);
        var transaction = Transaction.NewPayout(
            command.BusinessId,
            command.IdempotencyKey,
            requestHash,
            reference,
            command.Amount,
            rule.Calculate(command.Amount),
            destination,
            narration,
            _options.PayoutProvider,
            now,
            now + _options.RecoveryDelay);

        _db.ChangeTracker.Clear();
        _db.Transactions.Add(transaction);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, TransactionConstraintNames.IdempotencyKeyUnique))
        {
            _db.ChangeTracker.Clear();
            Transaction winner = (await FindByIdempotencyKeyAsync(command.BusinessId, command.IdempotencyKey, cancellationToken))!;
            return Replay(winner, requestHash);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, TransactionConstraintNames.ReferenceUnique))
        {
            _db.ChangeTracker.Clear();
            return Result.Failure<TransactionDto>(TransactionErrors.DuplicateReference(transaction.Reference));
        }

        // Reserve now so the caller learns about insufficient funds immediately; sending is left to the engine.
        await _engine.ResumeAsync(transaction.Id, maxSteps: 1, cancellationToken);
        return Result.Success(await GetDtoAsync(transaction.Id, cancellationToken));
    }

    public async Task<Result<TransactionDto>> RecordInboundCreditAsync(RecordInboundCreditCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Provider) || _providers.Find(command.Provider) is null)
        {
            return Result.Failure<TransactionDto>(TransactionErrors.UnknownProvider(command.Provider ?? string.Empty));
        }

        if (!IsPrintable(command.ProviderReference, Transaction.MaxExternalReferenceLength))
        {
            return Result.Failure<TransactionDto>(TransactionErrors.InvalidRequest("Provider reference is required (printable ASCII, at most 200 characters)."));
        }

        if (command.Amount is null || !command.Amount.IsPositive)
        {
            return Result.Failure<TransactionDto>(TransactionErrors.AmountOutOfRange("Amount must be positive."));
        }

        string? narration = Clean(command.Narration);
        if (narration is not null && !IsValidNarration(narration))
        {
            return Result.Failure<TransactionDto>(TransactionErrors.InvalidRequest($"Narration must be at most {Transaction.MaxNarrationLength} printable characters."));
        }

        // Money that has already arrived is recorded even for a business that is not (or no longer) active.
        Result<BusinessSummaryDto> business = await GetUsableBusinessAsync(command.BusinessId, command.Amount.Currency, requireActive: false, cancellationToken);
        if (business.IsFailure)
        {
            return Result.Failure<TransactionDto>(business.Error!);
        }

        Transaction? existing = await FindByExternalReferenceAsync(command.Provider, command.ProviderReference, cancellationToken);
        if (existing is not null)
        {
            return ReplayCredit(existing, command);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        FeeRule rule = await _fees.GetRuleAsync(command.BusinessId, TransactionKind.Collection, command.Amount.Currency, cancellationToken);
        Money fee = rule.Calculate(command.Amount);
        if (fee > command.Amount)
        {
            fee = command.Amount;
        }

        var transaction = Transaction.NewCollection(
            command.BusinessId, command.Provider, command.ProviderReference, command.Amount, fee, narration, now, now + _options.RecoveryDelay);

        _db.ChangeTracker.Clear();
        _db.Transactions.Add(transaction);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, TransactionConstraintNames.ExternalReferenceUnique))
        {
            _db.ChangeTracker.Clear();
            Transaction winner = (await FindByExternalReferenceAsync(command.Provider, command.ProviderReference, cancellationToken))!;
            return ReplayCredit(winner, command);
        }

        await _engine.ResumeAsync(transaction.Id, cancellationToken);
        return Result.Success(await GetDtoAsync(transaction.Id, cancellationToken));
    }

    public async Task<Result<TransactionDto>> SettleCollectionAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        Transaction? transaction = await _db.Transactions.SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (transaction is null)
        {
            return Result.Failure<TransactionDto>(TransactionErrors.NotFound(transactionId));
        }

        if (transaction.Kind != TransactionKind.Collection || transaction.Status is not (TransactionStatus.Succeeded or TransactionStatus.Settled))
        {
            return Result.Failure<TransactionDto>(TransactionErrors.NotSettleable(transaction.Status));
        }

        if (transaction.Status == TransactionStatus.Settled)
        {
            return Result.Success(TransactionMapping.ToDto(transaction, wasReplayed: true));
        }

        Guid? settlementId = null;
        if (transaction.Net.IsPositive)
        {
            Result<LedgerTransactionDto> settled = await _ledger.SettleCollectionAsync(transaction, cancellationToken);
            if (settled.IsFailure)
            {
                return Result.Failure<TransactionDto>(settled.Error!);
            }

            settlementId = settled.Value.Id;
        }

        transaction.Settle(settlementId, _timeProvider.GetUtcNow());
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent settlement won; its ledger posting is the same idempotent one.
            _db.ChangeTracker.Clear();
        }

        return Result.Success(await GetDtoAsync(transactionId, cancellationToken));
    }

    public async Task<Result<TransactionDto>> ApplyProviderReportAsync(ProviderReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!Enum.IsDefined(report.Outcome) || string.IsNullOrWhiteSpace(report.Provider) || string.IsNullOrWhiteSpace(report.RequestReference))
        {
            return Result.Failure<TransactionDto>(TransactionErrors.InvalidRequest("Provider, request reference and a valid outcome are required."));
        }

        Result<Guid> applied = await _engine.ApplyProviderReportAsync(report, cancellationToken);
        return applied.IsFailure
            ? Result.Failure<TransactionDto>(applied.Error!)
            : Result.Success(await GetDtoAsync(applied.Value, cancellationToken));
    }

    public async Task<Result<TransactionDto>> GetAsync(Guid businessId, Guid transactionId, CancellationToken cancellationToken)
    {
        Transaction? transaction = await _db.Transactions.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == transactionId && t.BusinessId == businessId, cancellationToken);
        return transaction is null
            ? Result.Failure<TransactionDto>(TransactionErrors.NotFound(transactionId))
            : Result.Success(TransactionMapping.ToDto(transaction));
    }

    /// <summary>Canonical, length-prefixed encoding so no two different requests can produce the same hash input.</summary>
    internal static string PayoutRequestHash(Money amount, string? reference, PayoutDestination destination, string? narration)
    {
        var builder = new StringBuilder();
        foreach (string? field in new[]
        {
            nameof(TransactionKind.Payout),
            amount.MinorUnits.ToString(CultureInfo.InvariantCulture),
            amount.Currency.Code,
            reference,
            destination.BankCode,
            destination.AccountNumber,
            destination.AccountName,
            narration,
        })
        {
            string value = field ?? string.Empty;
            builder.Append(field is null ? "-1" : value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private Result ValidatePayout(InitiatePayoutCommand command)
    {
        if (!IsPrintable(command.IdempotencyKey, Transaction.MaxIdempotencyKeyLength))
        {
            return Result.Failure(TransactionErrors.InvalidRequest("Idempotency key is required (printable ASCII, at most 255 characters)."));
        }

        if (command.Amount is null || !command.Amount.IsPositive)
        {
            return Result.Failure(TransactionErrors.AmountOutOfRange("Amount must be positive."));
        }

        if (command.Amount.MinorUnits > _options.MaxPayoutMinorUnits)
        {
            return Result.Failure(TransactionErrors.AmountOutOfRange(
                FormattableString.Invariant($"Amount exceeds the maximum single payout of {_options.MaxPayoutMinorUnits} minor units.")));
        }

        if (Clean(command.Reference) is { } reference
            && (!ReferencePattern().IsMatch(reference) || reference.StartsWith(GeneratedReferencePrefix, StringComparison.OrdinalIgnoreCase)))
        {
            return Result.Failure(TransactionErrors.InvalidRequest(
                $"Reference must be 1-{Transaction.MaxReferenceLength} letters, digits, '.', '_' or '-', and must not start with '{GeneratedReferencePrefix}'."));
        }

        if (command.Destination is null
            || !BankCodePattern().IsMatch(command.Destination.BankCode?.Trim() ?? string.Empty)
            || !AccountNumberPattern().IsMatch(command.Destination.AccountNumber?.Trim() ?? string.Empty))
        {
            return Result.Failure(TransactionErrors.InvalidRequest("Destination needs a bank code (3-20 letters or digits) and an account number (6-20 digits)."));
        }

        if (Clean(command.Destination.AccountName) is { Length: > 200 })
        {
            return Result.Failure(TransactionErrors.InvalidRequest("Account name must be at most 200 characters."));
        }

        return Clean(command.Narration) is { } narration && !IsValidNarration(narration)
            ? Result.Failure(TransactionErrors.InvalidRequest($"Narration must be at most {Transaction.MaxNarrationLength} printable characters."))
            : Result.Success();
    }

    private async Task<Result<BusinessSummaryDto>> GetUsableBusinessAsync(Guid businessId, Currency currency, bool requireActive, CancellationToken cancellationToken)
    {
        BusinessSummaryDto? business = await _businesses.GetBusinessAsync(businessId, cancellationToken);
        if (business is null)
        {
            return Result.Failure<BusinessSummaryDto>(TransactionErrors.BusinessNotFound(businessId));
        }

        bool active = business.Status == BusinessStatus.Active
            || (_environment == PlatformEnvironment.Sandbox && business.Status == BusinessStatus.Onboarding);
        if (requireActive && !active)
        {
            return Result.Failure<BusinessSummaryDto>(TransactionErrors.BusinessNotActive);
        }

        return business.SettlementCurrency.Equals(currency)
            ? Result.Success(business)
            : Result.Failure<BusinessSummaryDto>(TransactionErrors.CurrencyNotSupported(currency.Code));
    }

    private Task<Transaction?> FindByIdempotencyKeyAsync(Guid businessId, string idempotencyKey, CancellationToken cancellationToken) =>
        _db.Transactions.AsNoTracking().SingleOrDefaultAsync(t => t.BusinessId == businessId && t.IdempotencyKey == idempotencyKey, cancellationToken);

    private Task<Transaction?> FindByExternalReferenceAsync(string provider, string externalReference, CancellationToken cancellationToken) =>
        _db.Transactions.AsNoTracking().SingleOrDefaultAsync(t => t.Provider == provider && t.ExternalReference == externalReference, cancellationToken);

    private async Task<TransactionDto> GetDtoAsync(Guid transactionId, CancellationToken cancellationToken) =>
        TransactionMapping.ToDto(await _db.Transactions.AsNoTracking().SingleAsync(t => t.Id == transactionId, cancellationToken));

    private static Result<TransactionDto> Replay(Transaction existing, string requestHash) =>
        existing.RequestHash == requestHash
            ? Result.Success(TransactionMapping.ToDto(existing, wasReplayed: true))
            : Result.Failure<TransactionDto>(TransactionErrors.IdempotencyKeyReused);

    /// <summary>A provider repeating a reference with different details is an anomaly, not a replay.</summary>
    private static Result<TransactionDto> ReplayCredit(Transaction existing, RecordInboundCreditCommand command) =>
        existing.BusinessId == command.BusinessId && existing.Amount.Equals(command.Amount)
            ? Result.Success(TransactionMapping.ToDto(existing, wasReplayed: true))
            : Result.Failure<TransactionDto>(TransactionErrors.IdempotencyKeyReused);

    private static bool IsUniqueViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && postgres.ConstraintName == constraintName;

    private static bool IsPrintable(string? value, int maxLength) =>
        !string.IsNullOrEmpty(value) && value.Length <= maxLength && value.All(c => c is >= '!' and <= '~');

    private static bool IsValidNarration(string narration) =>
        narration.Length <= Transaction.MaxNarrationLength && !narration.Any(char.IsControl);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex("^[A-Za-z0-9]{3,20}$")]
    private static partial Regex BankCodePattern();

    [GeneratedRegex("^[0-9]{6,20}$")]
    private static partial Regex AccountNumberPattern();
}

internal static class TransactionMapping
{
    public static TransactionDto ToDto(Transaction transaction, bool wasReplayed = false) => new(
        transaction.Id,
        transaction.BusinessId,
        transaction.Kind,
        transaction.Status,
        transaction.Amount,
        transaction.Fee,
        transaction.Reference,
        transaction.Kind == TransactionKind.Payout
            ? new PayoutDestination(transaction.DestinationBankCode!, transaction.DestinationAccountNumber!, transaction.DestinationAccountName)
            : null,
        transaction.Narration,
        transaction.Provider,
        transaction.FailureCode,
        transaction.FailureMessage,
        transaction.RequiresAttention,
        transaction.CreatedAt,
        transaction.UpdatedAt,
        transaction.CompletedAt,
        wasReplayed);

    public static StateTransitionDto ToDto(StateTransition transition) =>
        new(transition.FromStatus, transition.ToStatus, transition.Reason, transition.Source, transition.OccurredAt);

    public static ProviderAttemptDto ToDto(ProviderAttempt attempt) => new(
        attempt.Id,
        attempt.Number,
        attempt.Provider,
        attempt.RequestReference,
        attempt.ProviderReference,
        attempt.Status,
        attempt.ErrorCode,
        attempt.InquiryCount,
        attempt.SubmittedAt,
        attempt.CompletedAt);
}
