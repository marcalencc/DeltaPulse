using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Tests;

/// <summary>Stands in for Redis, so tests can run without it.</summary>
public sealed class InMemorySnapshotStore(IOptions<StorageOptions> options, TimeProvider time) : ISnapshotStore
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, EventSnapshot> _latest = [];
    private DateTimeOffset _nextCleanup;
    private volatile string[] _sources = [];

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

    public Task SaveSourcesAsync(string[] names)
    {
        _sources = names;
        return Task.CompletedTask;
    }

    public Task<string[]> GetSourcesAsync() => Task.FromResult(_sources);

    public Task PingAsync() => Task.CompletedTask;
}
