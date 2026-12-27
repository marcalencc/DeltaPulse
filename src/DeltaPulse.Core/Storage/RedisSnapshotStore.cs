using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Pipeline;
using StackExchange.Redis;

namespace DeltaPulse.Core.Storage;

/// <summary>Shares the latest prices between every running copy of the app.</summary>
public sealed class RedisSnapshotStore(
    IConnectionMultiplexer redis, IOptions<PipelineOptions> options, TimeProvider time) : ISnapshotStore
{
    // The {deltapulse} tag keeps the keys on one node if Redis is ever clustered.
    private static readonly RedisKey[] Keys =
    [
        "{deltapulse}:snapshots", // key -> JSON
        "{deltapulse}:prices",    // key -> probability
        "{deltapulse}:seen",      // key scored by timestamp
    ];

    // Compare and write in one step, so copies of the app can't overwrite each other's newer prices.
    private const string UpdateScript = """
        local seen = redis.call('ZSCORE', KEYS[3], ARGV[1])
        if seen and tonumber(ARGV[2]) < tonumber(seen) then return 0 end
        local changed = redis.call('HGET', KEYS[2], ARGV[1]) ~= ARGV[3]
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[4])
        redis.call('HSET', KEYS[2], ARGV[1], ARGV[3])
        redis.call('ZADD', KEYS[3], ARGV[2], ARGV[1])
        return changed and 1 or 0
        """;

    private const string ReadLiveScript = """
        for _, key in ipairs(redis.call('ZRANGEBYSCORE', KEYS[3], '-inf', '(' .. ARGV[1])) do
            redis.call('HDEL', KEYS[1], key)
            redis.call('HDEL', KEYS[2], key)
            redis.call('ZREM', KEYS[3], key)
        end
        return redis.call('HVALS', KEYS[1])
        """;

    public async Task<bool> TryUpdateAsync(EventSnapshot snapshot)
    {
        var result = await redis.GetDatabase().ScriptEvaluateAsync(UpdateScript, Keys,
        [
            snapshot.Key(),
            snapshot.TimestampUtc.ToUnixTimeMilliseconds(),
            snapshot.ImpliedProbability.ToString("F4", CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(snapshot, OddsJsonContext.Default.EventSnapshot),
        ]);
        return (int)result == 1;
    }

    public async Task<IReadOnlyList<EventSnapshot>> GetLiveAsync()
    {
        var cutoff = (time.GetUtcNow() - options.Value.SnapshotMaxAge).ToUnixTimeMilliseconds();
        var values = (string?[]?)await redis.GetDatabase().ScriptEvaluateAsync(ReadLiveScript, Keys, [cutoff]) ?? [];
        return
        [
            .. values
                .Select(json => JsonSerializer.Deserialize(json!, OddsJsonContext.Default.EventSnapshot)!)
                .OrderBy(snapshot => snapshot.Key(), StringComparer.Ordinal),
        ];
    }

    public Task PingAsync() => redis.GetDatabase().PingAsync();
}
