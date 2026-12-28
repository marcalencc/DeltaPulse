using DeltaPulse.Core.Odds;

namespace DeltaPulse.Core.Storage;

/// <summary>Holds the latest price for each source, match and outcome.</summary>
public interface ISnapshotStore
{
    /// <summary>
    /// Returns true if the price is new or changed. Returns false for an older price, which is discarded,
    /// and for an unchanged one, which only refreshes the timestamp.
    /// </summary>
    Task<bool> TryUpdateAsync(EventSnapshot snapshot);

    /// <summary>Latest prices, leaving out any not confirmed within <c>SnapshotMaxAge</c>. In no particular order.</summary>
    Task<IReadOnlyList<EventSnapshot>> GetLiveAsync();

    /// <summary>Throws if the store can't be reached.</summary>
    Task PingAsync();
}
