using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Rasch.Transactions.Application;

/// <summary>
/// Advances due transactions: sends reserved payouts, inquires about unknown outcomes and retries interrupted steps.
/// Any number of instances may run; claims use <c>FOR UPDATE SKIP LOCKED</c> plus a lease.
/// </summary>
internal sealed partial class TransactionProcessingService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<TransactionsOptions> _options;
    private readonly ILogger<TransactionProcessingService> _logger;

    public TransactionProcessingService(IServiceScopeFactory scopeFactory, IOptions<TransactionsOptions> options, ILogger<TransactionProcessingService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ProcessingOptions processing = _options.Value.Processing;
        using var timer = new PeriodicTimer(processing.PollInterval);
        do
        {
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                var engine = scope.ServiceProvider.GetRequiredService<TransactionEngine>();
                while (await engine.ProcessDueAsync(processing.BatchSize, stoppingToken) == processing.BatchSize)
                {
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The processor must survive transient failures and retry on the next tick.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogRunFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Transaction processing run failed")]
    private partial void LogRunFailed(Exception exception);
}
