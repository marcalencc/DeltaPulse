using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources.Mock;

namespace DeltaPulse.Tests;

public class ApiTests
{
    [Fact]
    public async Task Mock_soccer_odds_reach_the_live_endpoint()
    {
        await using var app = CreateApp(mockEnabled: true);
        var client = app.CreateClient();
        IReadOnlyList<EventSnapshot> live = [];
        for (var i = 0; i < 100 && live.Count < MockOddsGenerator.FixtureCount * 3; i++)
        {
            await Task.Delay(50);
            live = (await client.GetFromJsonAsync("/api/v1/events/live", OddsJsonContext.Default.IReadOnlyListEventSnapshot))!;
        }

        Assert.Equal(MockOddsGenerator.FixtureCount * 3, live.Count);
        Assert.All(live, s => Assert.Equal("Mock", s.Source));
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

    private static WebApplicationFactory<Program> CreateApp(bool mockEnabled) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseSetting("Sources:Mock:Enabled", mockEnabled.ToString())
            .UseSetting("Sources:Polymarket:Enabled", "false")
            .UseSetting("Sources:Kalshi:Enabled", "false")
            .UseSetting("ConnectionStrings:Redis", ""));
}
