using Rasch.SharedKernel.Monetary;

namespace Rasch.Ledger.Contracts;

/// <summary>
/// Chart-of-accounts naming conventions: <c>{type}:{category}:{owner}:{currency}[:{bucket}]</c>.
/// Balance buckets (pending, available, reserve, payable) are separate accounts so moving money between them is a normal balanced transfer.
/// </summary>
public static class LedgerAccountCodes
{
    public static string MerchantPending(string merchantId, Currency currency) => Merchant(merchantId, currency, "pending");

    public static string MerchantAvailable(string merchantId, Currency currency) => Merchant(merchantId, currency, "available");

    public static string MerchantReserve(string merchantId, Currency currency) => Merchant(merchantId, currency, "reserve");

    public static string MerchantPayable(string merchantId, Currency currency) => Merchant(merchantId, currency, "payable");

    /// <summary>Amounts a partner institution owes us (e.g. collected but not yet settled to our bank).</summary>
    public static string PartnerReceivable(string partnerId, Currency currency) =>
        $"asset:partner:{Segment(partnerId)}:{CurrencySegment(currency)}:receivable";

    /// <summary>Our view of a real bank settlement account; reconciled against bank statements.</summary>
    public static string BankSettlement(string bankAccountId, Currency currency) =>
        $"asset:bank:{Segment(bankAccountId)}:{CurrencySegment(currency)}:settlement";

    public static string FeeRevenue(string feeType, Currency currency) =>
        $"revenue:fees:{Segment(feeType)}:{CurrencySegment(currency)}";

    /// <summary>Holding account for funds whose owner is not yet identified; must be cleared by reconciliation.</summary>
    public static string Suspense(Currency currency) => $"liability:suspense:{CurrencySegment(currency)}";

    private static string Merchant(string merchantId, Currency currency, string bucket) =>
        $"liability:merchant:{Segment(merchantId)}:{CurrencySegment(currency)}:{bucket}";

    private static string CurrencySegment(Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return currency.Code.ToLowerInvariant();
    }

    private static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim().ToLowerInvariant();
    }
}
