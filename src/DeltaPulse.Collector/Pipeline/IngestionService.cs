using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Collector.Sources;

namespace DeltaPulse.Collector.Pipeline;

/// <summary>Runs every registered source side by side and puts their prices on the queue.</summary>
public sealed class IngestionService(
    IEnumerable<IOddsSource> sources,
    SnapshotQueue queue,
    IOptions<PipelineOptions> options,
    TimeProvider time,
    ILogger<IngestionService> logger) : BackgroundService
{
    private static readonly TimeSpan MaxRestartDelay = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(sources.Select(source => RunAsync(source, stoppingToken)));

    private async Task RunAsync(IOddsSource source, CancellationToken stoppingToken)
    {
        var delay = options.Value.SourceRestartDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                logger.LogInformation("Starting source {Source}", source.Name);
                await foreach (var snapshot in source.StreamAsync(stoppingToken))
                {
                    queue.Enqueue(snapshot);
                    delay = options.Value.SourceRestartDelay;
                }

                logger.LogInformation("Source {Source} finished", source.Name);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Source {Source} failed; restarting in {Delay}", source.Name, delay);
            }

            try
            {
                await Task.Delay(delay, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = delay * 2 < MaxRestartDelay ? delay * 2 : MaxRestartDelay;
        }
    }
}
