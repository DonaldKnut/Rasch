using System.ComponentModel.DataAnnotations;

namespace Rasch.Transactions.Application;

public sealed class TransactionsOptions
{
    public const string SectionName = "Transactions";

    /// <summary>Provider used for new payouts. Production refuses sandbox providers.</summary>
    [Required]
    [StringLength(50, MinimumLength = 1)]
    public string PayoutProvider { get; set; } = "sandbox";

    /// <summary>How long reserved payout funds stay held; an unresolved payout past this needs an operator.</summary>
    [Range(typeof(TimeSpan), "01:00:00", "90.00:00:00")]
    public TimeSpan HoldLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Provider calls that take longer are abandoned and their outcome treated as unknown (never as failed).</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan ProviderCallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>If a processing step is interrupted (crash, deploy), the engine picks it up again after this delay.</summary>
    [Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan RecoveryDelay { get; set; } = TimeSpan.FromMinutes(2);

    [Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan InitialInquiryDelay { get; set; } = TimeSpan.FromSeconds(30);

    [Range(typeof(TimeSpan), "00:00:00", "1.00:00:00")]
    public TimeSpan MaxInquiryDelay { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>After this many inquiries without a definitive outcome an operator is alerted; inquiries continue.</summary>
    [Range(1, 1000)]
    public int InquiriesBeforeAttention { get; set; } = 10;

    /// <summary>Largest single payout, in minor units of the payout currency.</summary>
    [Range(1, long.MaxValue)]
    public long MaxPayoutMinorUnits { get; set; } = 1_000_000_000;

    [Required]
    public FeeRuleOptions CollectionFee { get; set; } = new() { PercentageBasisPoints = 150, CapMinorUnits = 200_000 };

    [Required]
    public FeeRuleOptions PayoutFee { get; set; } = new() { FlatMinorUnits = 5_000 };

    public ProcessingOptions Processing { get; set; } = new();
}

/// <summary>Placeholder platform pricing; real prices are a commercial decision and are overridden per business.</summary>
public sealed class FeeRuleOptions
{
    [Range(0, 10_000)]
    public int PercentageBasisPoints { get; set; }

    [Range(0, long.MaxValue)]
    public long FlatMinorUnits { get; set; }

    [Range(0, long.MaxValue)]
    public long? CapMinorUnits { get; set; }
}

public sealed class ProcessingOptions
{
    [Range(typeof(TimeSpan), "00:00:00.100", "00:10:00")]
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    [Range(1, 1000)]
    public int BatchSize { get; set; } = 50;

    /// <summary>A claimed transaction is invisible to other workers for this long; must exceed one processing step.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "01:00:00")]
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(2);
}
