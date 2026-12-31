using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeltaPulse.Collector.Pipeline;

public static class PipelineRegistration
{
    /// <summary>Collects from every registered source into the store, which is registered separately.</summary>
    public static IServiceCollection AddOddsPipeline(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PipelineOptions>()
            .Bind(configuration.GetSection("Pipeline"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PipelineMetrics>();
        services.AddSingleton<SnapshotQueue>();
        services.AddHostedService<SnapshotWorkerService>();
        services.AddHostedService<SourceListService>();
        services.AddHostedService<IngestionService>();
        return services;
    }
}
