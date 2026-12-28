using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Pipeline;

namespace DeltaPulse.Core.Storage;

/// <summary>For running a single copy of the app without Redis.</summary>
public sealed class InMemorySnapshotStore(IOptions<PipelineOptions> options, TimeProvider time) : ISnapshotStore
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, EventSnapshot> _latest = [];
    private DateTimeOffset _nextCleanup;

    public Task<bool> TryUpdateAsync(EventSnapshot snapshot)
    {
        var now = time.GetUtcNow();
        var cutoff = now - options.Value.SnapshotMaxAge;
        lock (_lock)
        {
            // Done here and not when reading, so expired prices don't pile up when nobody visits.
            if (now >= _nextCleanup)
            {
                foreach (var (oldKey, old) in _latest)
                {
                    if (old.TimestampUtc < cutoff)
                        _latest.Remove(oldKey);
                }

                _nextCleanup = now + CleanupInterval;
            }

            var key = snapshot.Key();
            var exists = _latest.TryGetValue(key, out var current) && current.TimestampUtc >= cutoff;
            if (exists && snapshot.TimestampUtc < current!.TimestampUtc)
                return Task.FromResult(false);

            _latest[key] = snapshot;
            return Task.FromResult(!exists || current!.ImpliedProbability != snapshot.ImpliedProbability);
        }
    }

    public Task<IReadOnlyList<EventSnapshot>> GetLiveAsync()
    {
        var cutoff = time.GetUtcNow() - options.Value.SnapshotMaxAge;
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<EventSnapshot>>(
                [.. _latest.Values.Where(snapshot => snapshot.TimestampUtc >= cutoff)]);
        }
    }

    public Task PingAsync() => Task.CompletedTask;
}
