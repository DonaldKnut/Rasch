using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rasch.Infrastructure.Persistence;

namespace Rasch.Infrastructure.Outbox;

public sealed partial class OutboxDispatcherService<TContext> : BackgroundService
    where TContext : ModuleDbContext
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxDispatcherService<TContext>> _logger;

    public OutboxDispatcherService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IOptions<OutboxOptions> options,
        ILogger<OutboxDispatcherService<TContext>> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(typeof(TContext).Name);
        using var timer = new PeriodicTimer(_options.PollingInterval, _timeProvider);

        do
        {
            try
            {
                int claimed;
                do
                {
                    await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                    OutboxProcessor<TContext> processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor<TContext>>();
                    claimed = await processor.ProcessBatchAsync(stoppingToken);
                }
                while (claimed == _options.BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCycleFailed(typeof(TContext).Name, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox dispatcher started for {Context}")]
    private partial void LogStarted(string context);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox dispatch cycle failed for {Context}")]
    private partial void LogCycleFailed(string context, Exception exception);
}

public static class OutboxServiceCollectionExtensions
{
    public static IServiceCollection AddOutboxDispatcher<TContext>(this IServiceCollection services)
        where TContext : ModuleDbContext
    {
        services.AddHostedService<OutboxDispatcherService<TContext>>();
        return services;
    }
}
