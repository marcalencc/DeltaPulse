using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;

namespace DeltaPulse.Collector.Sources.Mock;

/// <summary>Emits generated prices at a steady rate, for demos and load tests.</summary>
public sealed class MockOddsSource(IOptions<MockOddsOptions> options, TimeProvider time) : IOddsSource
{
    public const string SourceName = "Mock";
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(20);

    public string Name => SourceName;

    public async IAsyncEnumerable<EventSnapshot> StreamAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var generator = new MockOddsGenerator(options.Value.Seed);
        var rate = options.Value.TicksPerSecond;
        var started = time.GetTimestamp();
        long sent = 0;

        // Timers are too coarse for one wait per tick, so each wake-up sends whatever is due by now.
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var due = (long)(time.GetElapsedTime(started).TotalSeconds * rate);
            // After a long pause, skip ahead instead of sending more than a second's worth at once.
            sent = Math.Max(sent, due - rate);
            for (; sent < due; sent++)
                yield return generator.Next(time.GetUtcNow());
        }
    }
}
