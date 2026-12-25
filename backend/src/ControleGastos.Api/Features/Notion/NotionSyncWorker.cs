using System.Diagnostics;
using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Sends the queue in the background. An exception here must never stop the API.</summary>
public sealed class NotionSyncWorker(
    IServiceScopeFactory scopes,
    IDatabaseConnectionFactory db,
    NotionOutboxSignal signal,
    ILogger<NotionSyncWorker> logger) : BackgroundService
{
    private static readonly TimeSpan CleanUpInterval = TimeSpan.FromHours(1);

    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan FirstFailureDelay { get; set; } = TimeSpan.FromSeconds(5);

    private long _lastCleanUpAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!db.IsConfigured)
        {
            return;
        }

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var moreWork = await RunCycleAsync(stoppingToken);
                failures = 0;
                if (!moreWork)
                {
                    await signal.WaitAsync(PollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError("Ciclo de envio ao Notion falhou ({ExceptionType})", ex.GetType().Name);
                if (!await DelayAfterFailureAsync(failures++, stoppingToken))
                {
                    return;
                }
            }
        }
    }

    private async Task<bool> RunCycleAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<INotionOutboxRepository>();

        if (_lastCleanUpAt == 0 || Stopwatch.GetElapsedTime(_lastCleanUpAt) >= CleanUpInterval)
        {
            await outbox.CleanUpAsync(cancellationToken);
            _lastCleanUpAt = Stopwatch.GetTimestamp();
        }

        var moreWork = false;
        foreach (var userId in await outbox.ListUsersWithWorkAsync(cancellationToken))
        {
            await using var userScope = scopes.CreateAsyncScope();
            moreWork |= await userScope.ServiceProvider
                .GetRequiredService<NotionOutboxProcessor>()
                .RunAsync(userId, cancellationToken);
        }

        return moreWork;
    }

    /// <summary>5 s, 10 s, 20 s... up to the poll interval. Returns false when stopping.</summary>
    private async Task<bool> DelayAfterFailureAsync(int failures, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromTicks(
            Math.Min(FirstFailureDelay.Ticks << Math.Min(failures, 10), PollInterval.Ticks));
        try
        {
            await Task.Delay(delay, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
