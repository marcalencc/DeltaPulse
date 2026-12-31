using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using DeltaPulse.App;
using DeltaPulse.Collector;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources.Mock;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Tests;

/// <summary>The collector and the app, started from their own Program files and sharing one store.</summary>
public class ApiTests
{
    [Fact]
    public async Task Mock_soccer_odds_reach_the_odds_endpoints()
    {
        var store = NewStore();
        await using var collector = CreateCollector(store, mockEnabled: true);
        using var collectorClient = collector.CreateClient(); // Starts it.
        await using var app = CreateApp(store);
        var client = app.CreateClient();
        LiveEventsResponse? live = null;
        for (var i = 0; i < 100 && live?.Events.Sum(e => e.Markets.Sum(m => m.Prices.Count)) != MockOddsGenerator.FixtureCount * 3; i++)
        {
            await Task.Delay(100);
            live = await client.GetFromJsonAsync<LiveEventsResponse>("/api/v1/events/live");
        }

        Assert.Equal(MockOddsGenerator.FixtureCount, live!.Total);
        Assert.All(live.Events, e => Assert.Equal(3, Assert.Single(e.Markets).Prices.Count));

        var match = await client.GetFromJsonAsync<LiveEvent>("/api/v1/events/Mock/mock-001");
        Assert.Equal("mock-001", match!.EventId);
        await AssertProblem(await client.GetAsync("/api/v1/events/Mock/nope"), HttpStatusCode.NotFound);

        var filtered = await client.GetFromJsonAsync<LiveEventsResponse>("/api/v1/events/live?source=Other&source=mock&limit=2&offset=1");
        Assert.Equal((MockOddsGenerator.FixtureCount, 2, 1, 2),
            (filtered!.Total, filtered.Limit, filtered.Offset, filtered.Events.Count));

        var sources = await client.GetFromJsonAsync<SourcesResponse>("/api/v1/sources");
        Assert.Equal(("Mock", MockOddsGenerator.FixtureCount * 3), (sources!.Sources.Single().Name, sources.Sources.Single().Prices));
    }

    [Theory]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=501", "limit")]
    [InlineData("limit=abc", "limit")]
    [InlineData("offset=-1", "offset")]
    public async Task Bad_paging_is_rejected(string query, string field)
    {
        await using var app = CreateApp(NewStore());
        var problem = await AssertProblem(
            await app.CreateClient().GetAsync($"/api/v1/events/live?{query}"), HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Theory]
    [InlineData("/api/v1/events/live")]
    [InlineData("/api/v1/events/Mock/mock-001")]
    [InlineData("/api/v1/sources")]
    public async Task Odds_are_unavailable_when_the_store_cannot_be_read(string path)
    {
        await using var app = CreateApp(new BrokenStore());
        await AssertProblem(await app.CreateClient().GetAsync(path), HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task App_is_healthy_without_a_collector(string path)
    {
        await using var app = CreateApp(NewStore());
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/api/v1/stats")]
    public async Task Collector_responds_with_no_sources_enabled(string path)
    {
        await using var collector = CreateCollector(NewStore(), mockEnabled: false);
        Assert.Equal(HttpStatusCode.OK, (await collector.CreateClient().GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Source_without_live_prices_is_listed()
    {
        var store = NewStore();
        await store.SaveSourcesAsync(["Quiet"]);
        await using var app = CreateApp(store);
        var sources = await app.CreateClient().GetFromJsonAsync<SourcesResponse>("/api/v1/sources");
        Assert.Equal(new SourceStatus("Quiet", 0, 0, null), Assert.Single(sources!.Sources));
    }

    [Fact]
    public void App_and_collector_do_not_start_without_redis()
    {
        using var app = new WebApplicationFactory<LiveEventsResponse>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Redis", ""));
        using var collector = new WebApplicationFactory<PipelineStats>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:Redis", ""));
        Assert.Contains("ConnectionStrings:Redis", Assert.Throws<InvalidOperationException>(app.CreateClient).Message);
        Assert.Contains("ConnectionStrings:Redis", Assert.Throws<InvalidOperationException>(collector.CreateClient).Message);
    }

    private static async Task<JsonElement> AssertProblem(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static InMemorySnapshotStore NewStore() => new(Options.Create(new StorageOptions()), TimeProvider.System);

    private static WebApplicationFactory<LiveEventsResponse> CreateApp(ISnapshotStore store) =>
        new WebApplicationFactory<LiveEventsResponse>().WithWebHostBuilder(host => UseStore(host, store));

    private static WebApplicationFactory<PipelineStats> CreateCollector(ISnapshotStore store, bool mockEnabled) =>
        new WebApplicationFactory<PipelineStats>().WithWebHostBuilder(host => UseStore(host, store)
            .UseSetting("Sources:Mock:Enabled", mockEnabled.ToString())
            .UseSetting("Sources:Polymarket:Enabled", "false")
            .UseSetting("Sources:Kalshi:Enabled", "false")
            .UseSetting("Sources:SxBet:Enabled", "false"));

    private static IWebHostBuilder UseStore(IWebHostBuilder host, ISnapshotStore store) => host
        .UseSetting("ConnectionStrings:Redis", "never-used")
        .ConfigureTestServices(services => services.AddSingleton(store));

    private sealed class BrokenStore : ISnapshotStore
    {
        public Task<bool> TryUpdateAsync(EventSnapshot snapshot) => throw new InvalidOperationException("Simulated outage");
        public Task<IReadOnlyList<EventSnapshot>> GetLiveAsync() => throw new InvalidOperationException("Simulated outage");
        public Task SaveSourcesAsync(string[] names) => throw new InvalidOperationException("Simulated outage");
        public Task<string[]> GetSourcesAsync() => throw new InvalidOperationException("Simulated outage");
        public Task PingAsync() => throw new InvalidOperationException("Simulated outage");
    }
}
