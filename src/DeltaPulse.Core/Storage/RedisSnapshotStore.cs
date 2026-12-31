using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using StackExchange.Redis;

namespace DeltaPulse.Core.Storage;

/// <summary>Shares the latest prices between the collector and every running copy of the app.</summary>
public sealed class RedisSnapshotStore(
    IConnectionMultiplexer redis, IOptions<StorageOptions> options, TimeProvider time) : ISnapshotStore
{
    // The {deltapulse} tag keeps the keys on one node if Redis is ever clustered.
    private static readonly RedisKey[] Keys =
    [
        "{deltapulse}:snapshots", // key -> JSON
        "{deltapulse}:prices",    // key -> probability
        "{deltapulse}:seen",      // key scored by timestamp
    ];

    private static readonly RedisKey SourcesKey = "{deltapulse}:sources"; // Names as a JSON list.

    // Compare and write in one step, so an older price can never replace a newer one. Expired prices
    // are cleared here and not when reading, so reads never change anything. At most 100 per write, to stay quick.
    private const string UpdateScript = """
        for _, key in ipairs(redis.call('ZRANGEBYSCORE', KEYS[3], '-inf', '(' .. ARGV[5], 'LIMIT', 0, 100)) do
            redis.call('HDEL', KEYS[1], key)
            redis.call('HDEL', KEYS[2], key)
            redis.call('ZREM', KEYS[3], key)
        end
        local seen = redis.call('ZSCORE', KEYS[3], ARGV[1])
        if seen and tonumber(ARGV[2]) < tonumber(seen) then return 0 end
        local expired = seen and tonumber(seen) < tonumber(ARGV[5]) -- Not cleared yet, but no longer live.
        local changed = expired or redis.call('HGET', KEYS[2], ARGV[1]) ~= ARGV[3]
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[4])
        redis.call('HSET', KEYS[2], ARGV[1], ARGV[3])
        redis.call('ZADD', KEYS[3], ARGV[2], ARGV[1])
        return changed and 1 or 0
        """;

    private readonly Lock _lock = new();
    private Task<IReadOnlyList<EventSnapshot>>? _read;

    public async Task<bool> TryUpdateAsync(EventSnapshot snapshot)
    {
        var result = await redis.GetDatabase().ScriptEvaluateAsync(UpdateScript, Keys,
        [
            snapshot.Key(),
            snapshot.TimestampUtc.ToUnixTimeMilliseconds(),
            snapshot.ImpliedProbability.ToString("F4", CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(snapshot, OddsJsonContext.Default.EventSnapshot),
            Cutoff().ToUnixTimeMilliseconds(),
        ]);
        return (int)result == 1;
    }

    /// <summary>
    /// Callers that arrive during a read share it, so reads can't pile up on the connection that writes also use.
    /// A finished read is never reused.
    /// </summary>
    public Task<IReadOnlyList<EventSnapshot>> GetLiveAsync()
    {
        lock (_lock)
        {
            if (_read is null or { IsCompleted: true })
                _read = ReadLiveAsync();
            return _read;
        }
    }

    private async Task<IReadOnlyList<EventSnapshot>> ReadLiveAsync()
    {
        var cutoff = Cutoff();
        var values = await redis.GetDatabase().HashValuesAsync(Keys[0]);
        return
        [
            .. values
                .Select(json => JsonSerializer.Deserialize((string)json!, OddsJsonContext.Default.EventSnapshot)!)
                .Where(snapshot => snapshot.TimestampUtc >= cutoff),
        ];
    }

    public Task SaveSourcesAsync(string[] names) =>
        redis.GetDatabase().StringSetAsync(SourcesKey, JsonSerializer.Serialize(names, OddsJsonContext.Default.StringArray));

    public async Task<string[]> GetSourcesAsync()
    {
        var json = await redis.GetDatabase().StringGetAsync(SourcesKey);
        return json.IsNull ? [] : JsonSerializer.Deserialize((string)json!, OddsJsonContext.Default.StringArray)!;
    }

    public Task PingAsync() => redis.GetDatabase().PingAsync();

    private DateTimeOffset Cutoff() => time.GetUtcNow() - options.Value.SnapshotMaxAge;
}
