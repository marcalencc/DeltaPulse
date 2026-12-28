using DeltaPulse.Core.Storage;

namespace DeltaPulse.Api;

/// <summary>
/// The only reader of the store, so its load doesn't grow with visitors. Reading also clears expired prices,
/// which keeps the store from growing when nobody visits.
/// </summary>
public sealed class LiveOddsRefresher(
    ISnapshotStore store, LiveOddsView.Holder live, TimeProvider time, ILogger<LiveOddsRefresher> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            do
            {
                try
                {
                    var asOf = time.GetUtcNow();
                    live.Replace(new LiveOddsView(await store.GetLiveAsync().WaitAsync(stoppingToken), asOf));
                    if (failing)
                        logger.LogInformation("Live odds are refreshing again");
                    failing = false;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Logged once per outage, not every second.
                    if (!failing)
                        logger.LogError(ex, "Could not refresh live odds; trying again every {Interval}", Interval);
                    failing = true;
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
