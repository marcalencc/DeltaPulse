using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Pipeline;
using DeltaPulse.Collector.Sources;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Tests;

public class PipelineTests
{
    [Fact]
    public async Task Full_queue_drops_the_oldest_and_counts_it()
    {
        var metrics = new PipelineMetrics();
        var queue = new SnapshotQueue(Options.Create(new PipelineOptions { QueueCapacity = 3 }), metrics);
        for (var i = 1; i <= 5; i++)
            queue.Enqueue(Snapshot(i.ToString()));

        Assert.Equal(3, queue.Count);
        Assert.Equal(5, metrics.Received);
        Assert.Equal(2, metrics.Dropped);
        await using var reader = queue.ReadAllAsync(default).GetAsyncEnumerator();
        await reader.MoveNextAsync();
        Assert.Equal("3", reader.Current.EventId);
    }

    [Fact]
    public async Task Failing_source_is_restarted_without_stopping_the_others()
    {
        using var host = BuildHost(services => services
            .AddOddsSource<FlakySource>(Enabled("Flaky"), "Flaky")
            .AddOddsSource<SteadySource>(Enabled("Steady"), "Steady"));
        await host.StartAsync();

        var store = host.Services.GetRequiredService<ISnapshotStore>();
        await WaitUntil(async () =>
            (await store.GetLiveAsync()).Select(s => s.EventId).ToHashSet().IsSupersetOf(["steady", "flaky-2"]));
        await host.StopAsync();
    }

    [Fact]
    public void Disabled_source_is_not_registered()
    {
        var services = new ServiceCollection();
        services.AddOddsSource<SteadySource>(new ConfigurationBuilder().Build(), "Steady");
        Assert.Empty(services);
    }

    private static IHost BuildHost(Action<IServiceCollection> addSources)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection([new("Pipeline:SourceRestartDelay", "00:00:00.010")]);
        builder.Services.AddSingleton<ISnapshotStore, InMemorySnapshotStore>();
        builder.Services.AddOddsPipeline(builder.Configuration);
        addSources(builder.Services);
        return builder.Build();
    }

    private static IConfiguration Enabled(string name) =>
        new ConfigurationBuilder().AddInMemoryCollection([new($"Sources:{name}:Enabled", "true")]).Build();

    private static async Task WaitUntil(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!await condition())
            await Task.Delay(10, timeout.Token);
    }

    private static EventSnapshot Snapshot(string id) =>
        EventSnapshot.FromProbability(id, "Test", "Market", MatchOutcome.HomeWin, 0.5m, DateTimeOffset.UtcNow);

    private sealed class FlakySource : IOddsSource
    {
        private int _starts;
        public string Name => "Flaky";

        public async IAsyncEnumerable<EventSnapshot> StreamAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            if (++_starts == 1)
                throw new HttpRequestException("Simulated outage");
            yield return Snapshot($"flaky-{_starts}");
        }
    }

    private sealed class SteadySource : IOddsSource
    {
        public string Name => "Steady";

        public async IAsyncEnumerable<EventSnapshot> StreamAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield return Snapshot("steady");
        }
    }
}
