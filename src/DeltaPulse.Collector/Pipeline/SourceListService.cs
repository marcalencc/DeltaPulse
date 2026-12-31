using DeltaPulse.Collector.Sources;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Collector.Pipeline;

/// <summary>
/// Tells the app which sources are switched on, so one without live prices is still listed. Repeated in case Redis
/// was down or lost its data.
/// </summary>
public sealed class SourceListService(
    IEnumerable<IOddsSource> sources,
    ISnapshotStore store,
    TimeProvider time,
    ILogger<SourceListService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string[] names = [.. sources.Select(source => source.Name)];
        try
        {
            while (true)
            {
                try
                {
                    await store.SaveSourcesAsync(names);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Could not store the list of sources");
                }

                await Task.Delay(Interval, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
