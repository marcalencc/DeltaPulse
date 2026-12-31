using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace DeltaPulse.Core.Storage;

public static class StoreRegistration
{
    /// <summary>
    /// Keeps the odds in the Redis at the "Redis" connection string. It is required, because Redis is the only link
    /// between the collector and the app.
    /// </summary>
    public static IServiceCollection AddOddsStore(this IServiceCollection services, IConfiguration configuration)
    {
        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
            throw new InvalidOperationException("Set ConnectionStrings:Redis, for example to localhost:6379.");

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection("Storage"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var redisOptions = ConfigurationOptions.Parse(redis);
            redisOptions.AbortOnConnectFail = false; // Start anyway and keep retrying if Redis is down.
            return ConnectionMultiplexer.Connect(redisOptions);
        });
        services.AddSingleton<ISnapshotStore, RedisSnapshotStore>();
        return services;
    }
}
