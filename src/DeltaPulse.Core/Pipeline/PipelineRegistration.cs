using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DeltaPulse.Core.Storage;
using StackExchange.Redis;

namespace DeltaPulse.Core.Pipeline;

public static class PipelineRegistration
{
    /// <summary>Uses Redis when the "Redis" connection string is set, otherwise this process's memory.</summary>
    public static IServiceCollection AddOddsPipeline(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PipelineOptions>()
            .Bind(configuration.GetSection("Pipeline"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PipelineMetrics>();
        services.AddSingleton<SnapshotQueue>();

        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.AddSingleton<ISnapshotStore, InMemorySnapshotStore>();
        }
        else
        {
            services.AddSingleton<IConnectionMultiplexer>(_ =>
            {
                var redisOptions = ConfigurationOptions.Parse(redis);
                redisOptions.AbortOnConnectFail = false; // Start anyway and keep retrying if Redis is down.
                return ConnectionMultiplexer.Connect(redisOptions);
            });
            services.AddSingleton<ISnapshotStore, RedisSnapshotStore>();
        }

        services.AddHostedService<SnapshotWorkerService>();
        services.AddHostedService<IngestionService>();
        return services;
    }
}
