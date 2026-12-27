using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources;
using DeltaPulse.Core.Sources.Kalshi;
using DeltaPulse.Core.Sources.Polymarket;

namespace DeltaPulse.Tests;

/// <summary>Feeds the real sources made-up replies in each bookmaker's format. Nothing here uses the network.</summary>
public class PollingSourceTests
{
    [Fact]
    public async Task Polymarket_prices_are_read_from_every_page()
    {
        var api = new FakeApi(
            $$"""{"markets":[{{Polymarket("Home FC", "0.4")}},{{Polymarket("Draw (Home FC vs. Away FC)", "0.3")}}],"next_cursor":"a+b"}""",
            $$"""{"markets":[{{Polymarket("Away FC", "0.32")}}]}""");

        var prices = await ReadAsync(CreatePolymarket(api), 3);

        Assert.Equal([MatchOutcome.HomeWin, MatchOutcome.Draw, MatchOutcome.AwayWin], prices.Select(p => p.Outcome));
        Assert.Equal([0.4m, 0.3m, 0.32m], prices.Select(p => p.ImpliedProbability));
        Assert.All(prices, p => Assert.Equal(
            ("7", "Polymarket", "Home FC vs Away FC: Match result"), (p.EventId, p.Source, p.MarketName)));
        Assert.Contains("after_cursor=a%2Bb", api.Requests[1]);
    }

    [Theory]
    [InlineData("Home FC", "null", "false", "true")]
    [InlineData("Home FC", "1", "false", "true")]
    [InlineData("Home FC", "0.4", "true", "true")]
    [InlineData("Home FC", "0.4", "false", "false")]
    [InlineData("Someone else", "0.4", "false", "true")]
    public async Task Polymarket_skips_markets_without_a_usable_price(string team, string ask, string ended, string open)
    {
        var api = new FakeApi(
            $$"""{"markets":[{{Polymarket(team, ask, ended, open)}},{{Polymarket("Away FC", "0.5")}}]}""");

        var price = Assert.Single(await ReadAsync(CreatePolymarket(api), 1));

        Assert.Equal(MatchOutcome.AwayWin, price.Outcome);
    }

    [Fact]
    public async Task Kalshi_prices_are_read_from_every_page_and_series()
    {
        var api = new FakeApi(
            $$"""{"events":[{{KalshiEvent("E1", Kalshi("Home", "0.2000"), Kalshi("Away", "0.5900"), Kalshi("Tie", "0.2300"))}}],"cursor":"next"}""",
            $$"""{"events":[{{KalshiEvent("E2", Kalshi("Home", "0.6000"))}}],"cursor":""}""",
            $$"""{"events":[{{KalshiEvent("E3", Kalshi("Home", "0.7000"))}}],"cursor":""}""");

        var prices = await ReadAsync(CreateKalshi(api, "S1", "S2"), 5);

        Assert.Equal(["E1", "E1", "E1", "E2", "E3"], prices.Select(p => p.EventId));
        Assert.Equal([MatchOutcome.HomeWin, MatchOutcome.AwayWin, MatchOutcome.Draw], prices.Take(3).Select(p => p.Outcome));
        Assert.Equal([0.2m, 0.59m, 0.23m, 0.6m, 0.7m], prices.Select(p => p.ImpliedProbability));
        Assert.All(prices, p => Assert.Equal(("Kalshi", "Home vs Away: Match result"), (p.Source, p.MarketName)));
        Assert.Contains("series_ticker=S1", api.Requests[1]);
        Assert.Contains("cursor=next", api.Requests[1]);
        Assert.Contains("series_ticker=S2", api.Requests[2]);
    }

    [Theory]
    [InlineData("Home", "1.0000", "active")]
    [InlineData("Home", "0.0000", "active")]
    [InlineData("Home", "0.4000", "inactive")]
    [InlineData("Someone else", "0.4000", "active")]
    public async Task Kalshi_skips_markets_without_a_usable_price(string team, string ask, string status)
    {
        var api = new FakeApi(
            $$"""{"events":[{{KalshiEvent("E1", Kalshi(team, ask, status), Kalshi("Away", "0.5000"))}}],"cursor":""}""");

        var price = Assert.Single(await ReadAsync(CreateKalshi(api, "S1"), 1));

        Assert.Equal(MatchOutcome.AwayWin, price.Outcome);
    }

    [Theory]
    [InlineData(0.55, 0.6, true)]
    [InlineData(0.49, 0.6, false)]
    [InlineData(null, 0.05, true)]
    [InlineData(null, 0.94, false)]
    [InlineData(0.99, 1.0, false)]
    public void Price_is_usable_only_when_buyers_and_sellers_nearly_agree(double? bid, double ask, bool usable) =>
        Assert.Equal(usable, new PolymarketOptions().IsUsable((decimal?)bid, (decimal)ask));

    [Fact]
    public async Task A_poll_that_fails_part_way_yields_nothing()
    {
        // The fake API answers 500 once it runs out of pages.
        var api = new FakeApi($$"""{"markets":[{{Polymarket("Home FC", "0.4")}}],"next_cursor":"more"}""");

        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync(CreatePolymarket(api), 1));
    }

    private static string Polymarket(string team, string ask, string ended = "false", string open = "true", string? bid = null) =>
        $$"""{"groupItemTitle":"{{team}}","bestBid":{{bid ?? ask}},"bestAsk":{{ask}},"acceptingOrders":{{open}},"events":[{"id":"7","title":"Home FC vs. Away FC","ended":{{ended}}}]}""";

    private static string KalshiEvent(string id, params string[] markets) =>
        $$"""{"event_ticker":"{{id}}","title":"Home vs Away","markets":[{{string.Join(',', markets)}}]}""";

    private static string Kalshi(string team, string ask, string status = "active", string? bid = null) =>
        $$"""{"yes_sub_title":"{{team}}","status":"{{status}}","yes_bid_dollars":"{{bid ?? ask}}","yes_ask_dollars":"{{ask}}"}""";

    private static PolymarketOddsSource CreatePolymarket(FakeApi api) =>
        new(new HttpClient(api) { BaseAddress = PolymarketOddsSource.BaseAddress }, Options.Create(new PolymarketOptions()), TimeProvider.System);

    private static KalshiOddsSource CreateKalshi(FakeApi api, params string[] series) =>
        new(new HttpClient(api) { BaseAddress = KalshiOddsSource.BaseAddress }, Options.Create(new KalshiOptions { Series = series }), TimeProvider.System);

    /// <summary>Stops after <paramref name="count"/> prices, because a source never ends by itself.</summary>
    private static async Task<List<EventSnapshot>> ReadAsync(IOddsSource source, int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var prices = new List<EventSnapshot>();
        await foreach (var price in source.StreamAsync(timeout.Token))
        {
            prices.Add(price);
            if (prices.Count == count)
                break;
        }

        return prices;
    }

    private sealed class FakeApi(params string[] pages) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Requests.Count > pages.Length
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage { Content = new StringContent(pages[Requests.Count - 1], Encoding.UTF8, "application/json") });
        }
    }
}
