using System.Runtime.CompilerServices;
using DeltaPulse.Core.Odds;

namespace DeltaPulse.Collector.Sources.Polling;

/// <summary>Base for bookmakers that are asked for all their prices every so often.</summary>
public abstract class PollingOddsSource(TimeSpan interval, TimeProvider time) : IOddsSource
{
    public abstract string Name { get; }

    /// <summary>
    /// Gets every current price. Return them only once the whole poll has worked: the pipeline waits longer
    /// after each failure in a row, and a partly successful poll would reset that wait.
    /// </summary>
    protected abstract Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken);

    public async IAsyncEnumerable<EventSnapshot> StreamAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            foreach (var snapshot in await FetchAsync(cancellationToken))
                yield return snapshot;

            await Task.Delay(interval, time, cancellationToken);
        }
    }
}
