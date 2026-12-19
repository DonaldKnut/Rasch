using Rasch.Ledger.Contracts;
using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;

namespace Rasch.Transactions.Application;

/// <summary>
/// The ledger postings behind each transaction step. Every posting's idempotency key and reference derive from the
/// transaction id and step name, so any step can be retried after a crash without a second financial effect.
/// <list type="bullet">
/// <item>Reserve: hold gross on merchant available → merchant payable.</item>
/// <item>Complete: post the hold, then Dr merchant payable (gross) / Cr partner receivable (amount) / Cr payout fee revenue (fee).</item>
/// <item>Release: void the hold.</item>
/// <item>Collect: Dr partner receivable (amount) / Cr merchant pending (net) / Cr collection fee revenue (fee).</item>
/// <item>Settle: Dr merchant pending / Cr merchant available (net).</item>
/// </list>
/// </summary>
internal sealed class TransactionLedger
{
    private const string BusinessOwner = "business";
    private const string PlatformOwner = "platform";

    private readonly ILedger _ledger;

    public TransactionLedger(ILedger ledger)
    {
        _ledger = ledger;
    }

    public static string Key(Transaction transaction, string step) => $"txn:{transaction.Id:N}:{step}";

    public async Task<Result<LedgerTransactionDto>> ReservePayoutAsync(Transaction transaction, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        Result<Guid> available = await EnsureMerchantAccountAsync(transaction, "available", cancellationToken);
        Result<Guid> payable = await EnsureMerchantAccountAsync(transaction, "payable", cancellationToken);
        if (FirstError(available, payable) is { } error)
        {
            return Result.Failure<LedgerTransactionDto>(error);
        }

        string key = Key(transaction, "reserve");
        return await _ledger.CreatePendingTransferAsync(
            new CreatePendingTransferRequest(key, key, "payout.reserve", available.Value, payable.Value, transaction.Gross, expiresAt,
                "Payout funds reserved", Metadata(transaction)),
            cancellationToken);
    }

    public async Task<Result<LedgerTransactionDto>> CompletePayoutAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        Guid holdId = transaction.HoldLedgerTransactionId
            ?? throw new InvalidOperationException($"Payout {transaction.Id} has no hold to complete.");

        string postKey = Key(transaction, "post");
        Result<LedgerTransactionDto> posted = await _ledger.PostPendingTransferAsync(
            new PostPendingTransferRequest(postKey, postKey, holdId, null, "Payout funds released to payable"),
            cancellationToken);
        if (posted.IsFailure)
        {
            return posted;
        }

        Result<Guid> payable = await EnsureMerchantAccountAsync(transaction, "payable", cancellationToken);
        Result<Guid> receivable = await EnsurePartnerReceivableAsync(transaction.Provider, transaction.Currency, cancellationToken);
        Result<Guid> revenue = await EnsureFeeRevenueAsync(TransactionKind.Payout, transaction.Currency, cancellationToken);
        if (FirstError(payable, receivable, revenue) is { } error)
        {
            return Result.Failure<LedgerTransactionDto>(error);
        }

        var entries = new List<EntryRequest>
        {
            new(payable.Value, EntrySide.Debit, transaction.Gross),
            new(receivable.Value, EntrySide.Credit, transaction.Amount),
        };
        if (transaction.Fee.IsPositive)
        {
            entries.Add(new EntryRequest(revenue.Value, EntrySide.Credit, transaction.Fee));
        }

        string key = Key(transaction, "payout");
        return await _ledger.PostTransferAsync(
            new PostTransferRequest(key, key, "payout.completed", entries, "Payout sent", Metadata(transaction)),
            cancellationToken);
    }

    /// <summary>Releases the hold. Succeeds if it is already voided or has expired (either way the funds are back).</summary>
    public async Task<Result> ReleasePayoutAsync(Transaction transaction, string reason, CancellationToken cancellationToken)
    {
        if (transaction.HoldLedgerTransactionId is not { } holdId)
        {
            return Result.Success();
        }

        Result<PendingTransferDto> voided = await _ledger.VoidPendingTransferAsync(new VoidPendingTransferRequest(holdId, reason), cancellationToken);
        if (voided.IsSuccess)
        {
            return Result.Success();
        }

        if (voided.Error!.Code == LedgerErrorCodes.PendingAlreadyResolved)
        {
            Result<PendingTransferDto> pending = await _ledger.GetPendingTransferAsync(holdId, cancellationToken);
            if (pending.IsSuccess && pending.Value.Status is PendingTransferStatus.Expired or PendingTransferStatus.Voided)
            {
                return Result.Success();
            }
        }

        return Result.Failure(voided.Error!);
    }

    public async Task<Result<LedgerTransactionDto>> PostCollectionAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        Result<Guid> receivable = await EnsurePartnerReceivableAsync(transaction.Provider, transaction.Currency, cancellationToken);
        Result<Guid> pending = await EnsureMerchantAccountAsync(transaction, "pending", cancellationToken);
        Result<Guid> revenue = await EnsureFeeRevenueAsync(TransactionKind.Collection, transaction.Currency, cancellationToken);
        if (FirstError(receivable, pending, revenue) is { } error)
        {
            return Result.Failure<LedgerTransactionDto>(error);
        }

        var entries = new List<EntryRequest> { new(receivable.Value, EntrySide.Debit, transaction.Amount) };
        if (transaction.Net.IsPositive)
        {
            entries.Add(new EntryRequest(pending.Value, EntrySide.Credit, transaction.Net));
        }

        if (transaction.Fee.IsPositive)
        {
            entries.Add(new EntryRequest(revenue.Value, EntrySide.Credit, transaction.Fee));
        }

        string key = Key(transaction, "collect");
        return await _ledger.PostTransferAsync(
            new PostTransferRequest(key, key, "collection.received", entries, "Inbound credit", Metadata(transaction)),
            cancellationToken);
    }

    public async Task<Result<LedgerTransactionDto>> SettleCollectionAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        Result<Guid> pending = await EnsureMerchantAccountAsync(transaction, "pending", cancellationToken);
        Result<Guid> available = await EnsureMerchantAccountAsync(transaction, "available", cancellationToken);
        if (FirstError(pending, available) is { } error)
        {
            return Result.Failure<LedgerTransactionDto>(error);
        }

        string key = Key(transaction, "settle");
        return await _ledger.PostTransferAsync(
            new PostTransferRequest(key, key, "collection.settled",
                [new(pending.Value, EntrySide.Debit, transaction.Net), new(available.Value, EntrySide.Credit, transaction.Net)],
                "Collection settled", Metadata(transaction)),
            cancellationToken);
    }

    private async Task<Result<Guid>> EnsureMerchantAccountAsync(Transaction transaction, string bucket, CancellationToken cancellationToken)
    {
        string merchantId = transaction.BusinessId.ToString("N");
        Currency currency = transaction.Currency;
        string code = bucket switch
        {
            "pending" => LedgerAccountCodes.MerchantPending(merchantId, currency),
            "available" => LedgerAccountCodes.MerchantAvailable(merchantId, currency),
            "payable" => LedgerAccountCodes.MerchantPayable(merchantId, currency),
            _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown merchant balance bucket."),
        };

        return Id(await _ledger.EnsureAccountAsync(
            new OpenAccountRequest(code, $"Business {merchantId} {bucket} ({currency.Code})", AccountType.Liability, currency,
                BusinessOwner, transaction.BusinessId.ToString()),
            cancellationToken));
    }

    /// <summary>
    /// What a provider owes us (collections) net of what we have instructed it to pay out. It can legitimately go
    /// negative between prefunding and settlement, so it allows a negative balance; reconciliation owns its accuracy.
    /// </summary>
    private async Task<Result<Guid>> EnsurePartnerReceivableAsync(string provider, Currency currency, CancellationToken cancellationToken) =>
        Id(await _ledger.EnsureAccountAsync(
            new OpenAccountRequest(LedgerAccountCodes.PartnerReceivable(provider, currency), $"{provider} receivable ({currency.Code})",
                AccountType.Asset, currency, PlatformOwner, $"provider:{provider}", AllowNegativeBalance: true),
            cancellationToken));

    private async Task<Result<Guid>> EnsureFeeRevenueAsync(TransactionKind kind, Currency currency, CancellationToken cancellationToken)
    {
        string feeType = kind == TransactionKind.Payout ? "payout" : "collection";
        return Id(await _ledger.EnsureAccountAsync(
            new OpenAccountRequest(LedgerAccountCodes.FeeRevenue(feeType, currency), $"{feeType} fee revenue ({currency.Code})",
                AccountType.Revenue, currency, PlatformOwner, "fees"),
            cancellationToken));
    }

    private static Result<Guid> Id(Result<LedgerAccountDto> account) =>
        account.IsSuccess ? Result.Success(account.Value.Id) : Result.Failure<Guid>(account.Error!);

    private static Error? FirstError(params Result[] results) => results.FirstOrDefault(r => r.IsFailure)?.Error;

    private static Dictionary<string, string> Metadata(Transaction transaction) => new(StringComparer.Ordinal)
    {
        ["transaction_id"] = transaction.Id.ToString(),
        ["business_id"] = transaction.BusinessId.ToString(),
    };
}
