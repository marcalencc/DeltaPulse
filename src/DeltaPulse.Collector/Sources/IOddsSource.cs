using DeltaPulse.Core.Odds;

namespace DeltaPulse.Collector.Sources;

/// <summary>
/// A place odds come from. To add a bookmaker, implement this and register it with
/// <see cref="OddsSourceRegistration.AddOddsSource{TSource}"/>; nothing else needs to change.
/// </summary>
public interface IOddsSource
{
    string Name { get; }

    /// <summary>
    /// Yields prices until cancelled. A polling source loops and waits between requests.
    /// If this throws, the source is restarted after a delay and other sources carry on.
    /// </summary>
    IAsyncEnumerable<EventSnapshot> StreamAsync(CancellationToken cancellationToken);
}
