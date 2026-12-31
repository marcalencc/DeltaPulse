using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Collector.Pipeline;

/// <summary>Takes prices off the queue and stores the ones that are new.</summary>
public sealed class SnapshotWorkerService(
    SnapshotQueue queue,
    ISnapshotStore store,
    PipelineMetrics metrics,
    IOptions<PipelineOptions> options,
    TimeProvider time,
    ILogger<SnapshotWorkerService> logger) : BackgroundService
{
    private static readonly TimeSpan PauseAfterFailure = TimeSpan.FromSeconds(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, options.Value.Workers).Select(_ => RunAsync(stoppingToken)));

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var snapshot in queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    if (await store.TryUpdateAsync(snapshot))
                        metrics.CountChanged();
                    else
                        metrics.CountIgnored();
                }
                catch (Exception ex)
                {
                    // This price is lost, but a newer one will follow. Pause so an outage doesn't flood the log.
                    metrics.CountFailed();
                    logger.LogError(ex, "Could not store a price from {Source}", snapshot.Source);
                    await Task.Delay(PauseAfterFailure, time, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
