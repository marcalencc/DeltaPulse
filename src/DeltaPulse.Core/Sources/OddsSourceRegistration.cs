using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using DeltaPulse.Core.Sources.Kalshi;
using DeltaPulse.Core.Sources.Mock;
using DeltaPulse.Core.Sources.Polling;
using DeltaPulse.Core.Sources.Polymarket;
using DeltaPulse.Core.Sources.SxBet;

namespace DeltaPulse.Core.Sources;

public static class OddsSourceRegistration
{
    /// <summary>Registers a source if <c>Sources:{name}:Enabled</c> is true.</summary>
    public static IServiceCollection AddOddsSource<TSource>(
        this IServiceCollection services, IConfiguration configuration, string name)
        where TSource : class, IOddsSource
    {
        if (IsEnabled(configuration, name))
            services.AddSingleton<IOddsSource, TSource>();

        return services;
    }

    /// <summary>
    /// Registers a source that polls a web API, if <c>Sources:{name}:Enabled</c> is true. The source gets an
    /// <see cref="HttpClient"/> with timeouts, retries that back off, and a circuit breaker, and its options
    /// come from <c>Sources:{name}</c>.
    /// </summary>
    public static IServiceCollection AddPollingOddsSource<TSource, TOptions>(
        this IServiceCollection services, IConfiguration configuration, string name, Uri baseAddress)
        where TSource : PollingOddsSource
        where TOptions : PollingOptions
    {
        if (!IsEnabled(configuration, name))
            return services;

        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection($"Sources:{name}"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient(name, client => client.BaseAddress = baseAddress)
            // The source keeps its client for good, so connections are renewed here to pick up DNS changes.
            .UseSocketsHttpHandler((handler, _) =>
            {
                handler.AutomaticDecompression = DecompressionMethods.All;
                handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            .AddStandardResilienceHandler();

        return services.AddSingleton<IOddsSource>(provider => ActivatorUtilities.CreateInstance<TSource>(
            provider, provider.GetRequiredService<IHttpClientFactory>().CreateClient(name)));
    }

    public static IServiceCollection AddPolymarketOddsSource(this IServiceCollection services, IConfiguration configuration) =>
        services.AddPollingOddsSource<PolymarketOddsSource, PolymarketOptions>(
            configuration, PolymarketOddsSource.SourceName, PolymarketOddsSource.BaseAddress);

    public static IServiceCollection AddKalshiOddsSource(this IServiceCollection services, IConfiguration configuration) =>
        services.AddPollingOddsSource<KalshiOddsSource, KalshiOptions>(
            configuration, KalshiOddsSource.SourceName, KalshiOddsSource.BaseAddress);

    public static IServiceCollection AddSxBetOddsSource(this IServiceCollection services, IConfiguration configuration) =>
        services.AddPollingOddsSource<SxBetOddsSource, SxBetOptions>(
            configuration, SxBetOddsSource.ConfigurationName, SxBetOddsSource.BaseAddress);

    public static IServiceCollection AddMockOddsSource(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MockOddsOptions>()
            .Bind(configuration.GetSection($"Sources:{MockOddsSource.SourceName}"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services.AddOddsSource<MockOddsSource>(configuration, MockOddsSource.SourceName);
    }

    private static bool IsEnabled(IConfiguration configuration, string name) =>
        configuration.GetValue<bool>($"Sources:{name}:Enabled");
}
