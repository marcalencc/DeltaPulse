using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Pipeline;

namespace DeltaPulse.Core.Storage;

/// <summary>For running a single copy of the app without Redis.</summary>
public sealed class InMemorySnapshotStore(IOptions<PipelineOptions> options, TimeProvider time) : ISnapshotStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, EventSnapshot> _latest = [];

    public Task<bool> TryUpdateAsync(EventSnapshot snapshot)
    {
        lock (_lock)
        {
            var key = snapshot.Key();
            var exists = _latest.TryGetValue(key, out var current);
            if (exists && snapshot.TimestampUtc < current!.TimestampUtc)
                return Task.FromResult(false);

            _latest[key] = snapshot;
            return Task.FromResult(!exists || current!.ImpliedProbability != snapshot.ImpliedProbability);
        }
    }

    public Task<IReadOnlyList<EventSnapshot>> GetLiveAsync()
    {
        var cutoff = time.GetUtcNow() - options.Value.SnapshotMaxAge;
        KeyValuePair<string, EventSnapshot>[] live;
        lock (_lock)
        {
            foreach (var (key, snapshot) in _latest)
            {
                if (snapshot.TimestampUtc < cutoff)
                    _latest.Remove(key);
            }

            live = [.. _latest];
        }

        // Sorted after the lock is released, so writers wait only for the copy.
        return Task.FromResult<IReadOnlyList<EventSnapshot>>(
            [.. live.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value)]);
    }

    public Task PingAsync() => Task.CompletedTask;
}
