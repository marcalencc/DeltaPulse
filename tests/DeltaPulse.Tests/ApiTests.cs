using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using DeltaPulse.Api;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources.Mock;
using DeltaPulse.Core.Storage;

namespace DeltaPulse.Tests;

public class ApiTests
{
    [Fact]
    public async Task Mock_soccer_odds_reach_the_odds_endpoints()
    {
        await using var app = CreateApp(mockEnabled: true);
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
        await using var app = CreateApp(mockEnabled: false);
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
        await using var app = CreateApp(mockEnabled: false).WithWebHostBuilder(host =>
            host.ConfigureTestServices(services => services.AddSingleton<ISnapshotStore, BrokenStore>()));
        await AssertProblem(await app.CreateClient().GetAsync(path), HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/api/v1/stats")]
    public async Task Endpoint_responds_with_no_sources_enabled(string path)
    {
        await using var app = CreateApp(mockEnabled: false);
        var response = await app.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/site.js", "text/javascript")]
    [InlineData("/site.css", "text/css")]
    public async Task Odds_page_is_served(string path, string mediaType)
    {
        await using var app = CreateApp(mockEnabled: false);
        var response = await app.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    private static async Task<JsonElement> AssertProblem(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static WebApplicationFactory<Program> CreateApp(bool mockEnabled) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseSetting("Sources:Mock:Enabled", mockEnabled.ToString())
            .UseSetting("Sources:Polymarket:Enabled", "false")
            .UseSetting("Sources:Kalshi:Enabled", "false")
            .UseSetting("Sources:SxBet:Enabled", "false")
            .UseSetting("ConnectionStrings:Redis", ""));

    private sealed class BrokenStore : ISnapshotStore
    {
        public Task<bool> TryUpdateAsync(EventSnapshot snapshot) => throw new InvalidOperationException("Simulated outage");
        public Task<IReadOnlyList<EventSnapshot>> GetLiveAsync() => throw new InvalidOperationException("Simulated outage");
        public Task PingAsync() => throw new InvalidOperationException("Simulated outage");
    }
}
