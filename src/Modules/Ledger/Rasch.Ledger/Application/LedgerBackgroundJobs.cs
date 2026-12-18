using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rasch.Ledger.Contracts;

namespace Rasch.Ledger.Application;

public sealed class LedgerJobsOptions
{
    public const string SectionName = "Ledger:Jobs";

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan PendingExpiryInterval { get; set; } = TimeSpan.FromSeconds(30);

    [Range(1, 5000)]
    public int PendingExpiryBatchSize { get; set; } = 200;

    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan IntegrityCheckInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>Releases expired holds so reserved funds do not stay locked when a caller never posts or voids.</summary>
internal sealed partial class PendingTransferExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<LedgerJobsOptions> _options;
    private readonly ILogger<PendingTransferExpiryService> _logger;

    public PendingTransferExpiryService(IServiceScopeFactory scopeFactory, IOptions<LedgerJobsOptions> options, ILogger<PendingTransferExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.Value.PendingExpiryInterval);
        do
        {
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                var ledger = scope.ServiceProvider.GetRequiredService<LedgerService>();
                int batchSize = _options.Value.PendingExpiryBatchSize;
                while (await ledger.ExpireDuePendingTransfersAsync(batchSize, stoppingToken) == batchSize)
                {
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The job must survive transient failures and retry on the next tick.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogExpiryFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Pending transfer expiry run failed")]
    private partial void LogExpiryFailed(Exception exception);
}

/// <summary>
/// Recomputes balances from the journal and checks every transaction balances. Any finding is a critical incident:
/// it means the ledger's invariants were broken outside the normal write path.
/// </summary>
internal sealed partial class LedgerIntegrityMonitorService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<LedgerJobsOptions> _options;
    private readonly ILogger<LedgerIntegrityMonitorService> _logger;

    public LedgerIntegrityMonitorService(IServiceScopeFactory scopeFactory, IOptions<LedgerJobsOptions> options, ILogger<LedgerIntegrityMonitorService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.Value.IntegrityCheckInterval);
        do
        {
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                var reporting = scope.ServiceProvider.GetRequiredService<ILedgerReporting>();
                LedgerIntegrityReportDto report = await reporting.VerifyIntegrityAsync(stoppingToken);

                if (report.IsHealthy)
                {
                    LogIntegrityHealthy();
                }
                else
                {
                    LogIntegrityViolation(report.BalanceDrifts.Count, report.UnbalancedTransactionIds.Count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The job must survive transient failures and retry on the next tick.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogCheckFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ledger integrity check passed")]
    private partial void LogIntegrityHealthy();

    [LoggerMessage(Level = LogLevel.Critical, Message = "LEDGER INTEGRITY VIOLATION: {DriftedAccounts} account balances drifted from the journal, {UnbalancedTransactions} transactions do not balance")]
    private partial void LogIntegrityViolation(int driftedAccounts, int unbalancedTransactions);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ledger integrity check failed to run")]
    private partial void LogCheckFailed(Exception exception);
}
