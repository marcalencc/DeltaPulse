using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Pipeline;
using DeltaPulse.Core.Storage;
using StackExchange.Redis;

namespace DeltaPulse.Tests;

/// <summary>The same rules must hold for every store.</summary>
public abstract class SnapshotStoreTests
{
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private readonly string _eventId = Guid.NewGuid().ToString("N"); // Keeps runs against a shared Redis apart.

    protected static IOptions<PipelineOptions> StoreOptions { get; } = Options.Create(new PipelineOptions());

    protected abstract ISnapshotStore Store { get; }

    protected async Task CheckUpdateRules()
    {
        Assert.True(await Store.TryUpdateAsync(Price(0.50m, 0)), "first price is new");
        Assert.False(await Store.TryUpdateAsync(Price(0.50m, 1)), "same price is ignored");
        Assert.Equal(_now.AddSeconds(1), (await Live())!.TimestampUtc, TimeSpan.FromMilliseconds(1));
        Assert.True(await Store.TryUpdateAsync(Price(0.55m, 2)), "changed price is kept");
        Assert.False(await Store.TryUpdateAsync(Price(0.60m, 1)), "older price is ignored");
        Assert.Equal(0.55m, (await Live())!.ImpliedProbability);
    }

    protected async Task CheckExpiry()
    {
        await Store.TryUpdateAsync(Price(0.5m, -3600));
        Assert.Null(await Live());
        Assert.True(await Store.TryUpdateAsync(Price(0.5m, 0)), "a price that comes back counts as new");
        Assert.NotNull(await Live());
    }

    private async Task<EventSnapshot?> Live() =>
        (await Store.GetLiveAsync()).SingleOrDefault(s => s.EventId == _eventId);

    private EventSnapshot Price(decimal probability, int seconds) => EventSnapshot.FromProbability(
        _eventId, "Test", "Market", MatchOutcome.HomeWin, probability, _now.AddSeconds(seconds));
}

public class InMemorySnapshotStoreTests : SnapshotStoreTests
{
    protected override ISnapshotStore Store { get; } = new InMemorySnapshotStore(StoreOptions, TimeProvider.System);

    [Fact]
    public Task Keeps_only_new_and_changed_prices() => CheckUpdateRules();

    [Fact]
    public Task Drops_prices_that_are_too_old() => CheckExpiry();

    [Fact]
    public async Task Clears_expired_prices_without_being_read()
    {
        var clock = new Clock { Now = DateTimeOffset.UtcNow };
        var store = new InMemorySnapshotStore(StoreOptions, clock);
        await store.TryUpdateAsync(At("old", clock.Now));
        clock.Now += StoreOptions.Value.SnapshotMaxAge + TimeSpan.FromSeconds(1);
        await store.TryUpdateAsync(At("new", clock.Now));

        clock.Now -= TimeSpan.FromMinutes(1); // "old" would count as live again if it were still stored.
        Assert.Equal("new", Assert.Single(await store.GetLiveAsync()).EventId);
    }

    private static EventSnapshot At(string id, DateTimeOffset time) =>
        EventSnapshot.FromProbability(id, "Test", "Market", MatchOutcome.HomeWin, 0.5m, time);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

public class RedisSnapshotStoreTests : SnapshotStoreTests
{
    private readonly Lazy<ISnapshotStore> _store = new(() => new RedisSnapshotStore(
        ConnectionMultiplexer.Connect(RedisFactAttribute.ConnectionString!), StoreOptions, TimeProvider.System));

    protected override ISnapshotStore Store => _store.Value;

    [RedisFact]
    public Task Keeps_only_new_and_changed_prices() => CheckUpdateRules();

    [RedisFact]
    public Task Drops_prices_that_are_too_old() => CheckExpiry();
}

/// <summary>Skipped unless DELTAPULSE_TEST_REDIS holds a connection string.</summary>
public sealed class RedisFactAttribute : FactAttribute
{
    public static string? ConnectionString => Environment.GetEnvironmentVariable("DELTAPULSE_TEST_REDIS");

    public RedisFactAttribute()
    {
        if (string.IsNullOrEmpty(ConnectionString))
            Skip = "Set DELTAPULSE_TEST_REDIS, for example to localhost:6379, to run this.";
    }
}
