using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources;
using DeltaPulse.Collector.Sources.Kalshi;
using DeltaPulse.Collector.Sources.Polymarket;

namespace DeltaPulse.Tests;

/// <summary>Feeds the real sources made-up replies in each bookmaker's format. Nothing here uses the network.</summary>
public class PollingSourceTests
{
    private static readonly DateTimeOffset Kickoff = new(2026, 12, 29, 19, 30, 0, TimeSpan.Zero);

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
    [InlineData("true", "1H", "43", "43'")]
    [InlineData("true", "HT", "", "HT")]
    [InlineData("true", "VFT", "", "FT")]
    [InlineData("false", "1H", "43", null)]
    public async Task Polymarket_gives_league_kickoff_and_live_score(string live, string period, string elapsed, string? clock)
    {
        var api = new FakeApi($$"""
            {"markets":[{"groupItemTitle":"Home FC","bestBid":0.4,"bestAsk":0.4,"acceptingOrders":true,"events":[{"id":"7",
            "title":"Home FC vs. Away FC","startTime":"2026-12-29T19:30:00Z","live":{{live}},"score":"1-2","period":"{{period}}",
            "elapsed":"{{elapsed}}","series":[{"title":"La Liga 2025"}]}]}]}
            """);

        var price = Assert.Single(await ReadAsync(CreatePolymarket(api), 1));

        Assert.Equal(new("La Liga", Kickoff, clock is null ? null : new(1, 2, clock)), price.Match);
    }

    [Theory]
    [InlineData("live", "2nd", "70'", "70'")]
    [InlineData("live", "1st", "01'", "1'")]
    [InlineData("live", "1st", "45+2'", "45+2'")]
    [InlineData("live", "1st", "00'", "0'")]
    [InlineData("live", "Halftime", "45'", "HT")]
    [InlineData("closed", "FT", "90'", "FT")]
    [InlineData("created", "", "", null)]
    public async Task Kalshi_gives_league_kickoff_and_live_score(string status, string half, string time, string? clock)
    {
        var api = new FakeApi($$"""{"events":[{{KalshiEvent("S1-A", Kalshi("Home", "0.2000"))}}],"cursor":""}""")
        {
            Milestones = """
                {"milestones":[{"id":"m1","start_date":"2026-12-29T19:30:00Z","primary_event_tickers":["S1TOTAL-A","S1-A"]},
                {"id":"other","start_date":"2026-12-29T19:30:00Z","primary_event_tickers":["S2-B"]}],"cursor":""}
                """,
            LiveData = $$"""
                {"live_datas":[{"milestone_id":"m1","details":{"status":"{{status}}","half":"{{half}}","time":"{{time}}",
                "home_same_game_score":1,"away_same_game_score":2} }]}
                """,
        };

        var price = Assert.Single(await ReadAsync(CreateKalshi(api, new TestClock { Now = Kickoff.AddHours(1) }, "S1"), 1));

        Assert.Equal(new("La Liga", Kickoff, clock is null ? null : new(1, 2, clock)), price.Match);
        Assert.EndsWith("live_data/batch?milestone_ids=m1", api.ScoreRequests[1]);
    }

    [Theory]
    [InlineData("\"startTime\":5")]
    [InlineData("\"startTime\":\"\"")]
    [InlineData("\"live\":\"yes\"")]
    [InlineData("\"live\":true,\"score\":1")]
    [InlineData("\"live\":true,\"score\":\"1\"")]
    [InlineData("\"series\":{\"title\":\"La Liga\"}")]
    [InlineData("\"series\":[{\"title\":7}]")]
    public async Task Polymarket_details_in_an_odd_format_do_not_cost_the_price(string details)
    {
        var api = new FakeApi($$"""
            {"markets":[{"groupItemTitle":"Home FC","bestBid":0.4,"bestAsk":0.4,"acceptingOrders":true,
            "events":[{"id":"7","title":"Home FC vs. Away FC",{{details}}}]}]}
            """);

        var price = Assert.Single(await ReadAsync(CreatePolymarket(api), 1));

        Assert.Equal((0.4m, new MatchInfo(null, null, null)), (price.ImpliedProbability, price.Match));
    }

    [Theory]
    [InlineData("2026-12-29T19:30:00Z")]
    [InlineData("2026-12-29T19:30:00")]
    [InlineData("2026-12-29 19:30:00+00")]
    [InlineData("2026-12-30T03:30:00+08:00")]
    public async Task Polymarket_kickoff_is_utc_unless_it_says_otherwise(string startTime)
    {
        var api = new FakeApi($$"""
            {"markets":[{"groupItemTitle":"Home FC","bestBid":0.4,"bestAsk":0.4,"acceptingOrders":true,
            "events":[{"id":"7","title":"Home FC vs. Away FC","startTime":"{{startTime}}"}]}]}
            """);

        Assert.Equal(Kickoff, Assert.Single(await ReadAsync(CreatePolymarket(api), 1)).Match!.KickoffUtc);
    }

    [Fact]
    public async Task Polymarket_minute_in_an_odd_format_leaves_the_score()
    {
        var api = new FakeApi("""
            {"markets":[{"groupItemTitle":"Home FC","bestBid":0.4,"bestAsk":0.4,"acceptingOrders":true,"events":[{"id":"7",
            "title":"Home FC vs. Away FC","live":true,"score":"1-2","period":"1H","elapsed":43}]}]}
            """);

        Assert.Equal(new(1, 2, "1H"), Assert.Single(await ReadAsync(CreatePolymarket(api), 1)).Match!.Score);
    }

    [Fact]
    public async Task Kalshi_league_in_an_odd_format_does_not_cost_the_price()
    {
        var api = new FakeApi($$"""{"events":[{{KalshiEvent("S1-A", Kalshi("Home", "0.2000"))}}],"cursor":""}"""
            .Replace("\"La Liga\"", "[1]"));

        Assert.Null(Assert.Single(await ReadAsync(CreateKalshi(api, "S1"), 1)).Match!.League);
    }

    [Fact]
    public async Task Kalshi_matches_without_usable_details_do_not_cost_the_other_scores()
    {
        var api = new FakeApi($$"""{"events":[{{KalshiEvent("S1-A", Kalshi("Home", "0.2000"))}}],"cursor":""}""")
        {
            Milestones = """
                {"milestones":[{"id":"x","start_date":null,"primary_event_tickers":["S1-X"]},
                {"id":"y","start_date":"soon","primary_event_tickers":["S1-Y"]},
                {"start_date":"2026-12-29T19:30:00Z","primary_event_tickers":["S1-Z"]},
                {"id":"m1","start_date":"2026-12-29T19:30:00Z","primary_event_tickers":["S1-A"]}]}
                """,
            LiveData = """
                {"live_datas":[{"milestone_id":"a","details":null},{"milestone_id":"b"},
                {"details":{"status":"live","half":"1st","time":"9'","home_same_game_score":0,"away_same_game_score":0} },
                {"milestone_id":"c","details":{"status":"live","home_same_game_score":"","away_same_game_score":0} },
                {"milestone_id":"m1","details":{"status":"live","half":"","home_same_game_score":1,"away_same_game_score":2} }]}
                """,
        };

        var price = Assert.Single(await ReadAsync(CreateKalshi(api, new TestClock { Now = Kickoff.AddHours(1) }, "S1"), 1));

        Assert.Equal(new("La Liga", Kickoff, new(1, 2, null)), price.Match);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"milestones":[{"id":"m1","start_date":1798572600,"primary_event_tickers":["S1-A"]}]}""")]
    public async Task Kalshi_keeps_giving_scores_when_the_list_of_matches_cannot_be_refreshed(string? badReply)
    {
        var page = $$"""{"events":[{{KalshiEvent("S1-A", Kalshi("Home", "0.2000"))}}],"cursor":""}""";
        var api = new FakeApi(page, page, page)
        {
            Milestones = """{"milestones":[{"id":"m1","start_date":"2026-12-29T19:30:00Z","primary_event_tickers":["S1-A"]}]}""",
            LiveData = """
                {"live_datas":[{"milestone_id":"m1","details":{"status":"live","half":"1st","time":"9'",
                "home_same_game_score":1,"away_same_game_score":0} }]}
                """,
        };
        var clock = new TestClock { Now = Kickoff.AddMinutes(9) };
        await using var prices = CreateKalshi(api, clock, "S1").StreamAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await prices.MoveNextAsync());

        api.Milestones = badReply; // Null makes the request fail.
        for (var poll = 0; poll < 2; poll++)
        {
            clock.Now += TimeSpan.FromMinutes(poll == 0 ? 11 : 0.5);
            Assert.True(await prices.MoveNextAsync());
            Assert.Equal(new("La Liga", Kickoff, new(1, 0, "9'")), prices.Current.Match);
        }

        // The list worked once, failed once, and wasn't asked for again half a minute later.
        Assert.Equal(2, api.ScoreRequests.Count(url => url.Contains("/milestones?")));
    }

    [Fact]
    public async Task Kalshi_prices_arrive_even_when_scores_fail()
    {
        var api = new FakeApi($$"""{"events":[{{KalshiEvent("S1-A", Kalshi("Home", "0.2000"))}}],"cursor":""}""");

        var price = Assert.Single(await ReadAsync(CreateKalshi(api, "S1"), 1));

        Assert.Single(api.ScoreRequests);
        Assert.Equal(new("La Liga", null, null), price.Match);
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
        $$"""{"event_ticker":"{{id}}","title":"Home vs Away","product_metadata":{"competition":"La Liga"},"markets":[{{string.Join(',', markets)}}]}""";

    private static string Kalshi(string team, string ask, string status = "active", string? bid = null) =>
        $$"""{"yes_sub_title":"{{team}}","status":"{{status}}","yes_bid_dollars":"{{bid ?? ask}}","yes_ask_dollars":"{{ask}}"}""";

    private static PolymarketOddsSource CreatePolymarket(FakeApi api) =>
        new(new HttpClient(api) { BaseAddress = PolymarketOddsSource.BaseAddress }, Options.Create(new PolymarketOptions()), TimeProvider.System);

    private static KalshiOddsSource CreateKalshi(FakeApi api, params string[] series) =>
        CreateKalshi(api, TimeProvider.System, series);

    private static KalshiOddsSource CreateKalshi(FakeApi api, TimeProvider time, params string[] series) =>
        new(new HttpClient(api) { BaseAddress = KalshiOddsSource.BaseAddress }, Options.Create(new KalshiOptions { Series = series }),
            time, NullLogger<KalshiOddsSource>.Instance);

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

        /// <summary>Kalshi's requests for matches and scores, which fail unless a reply is set.</summary>
        public List<string> ScoreRequests { get; } = [];
        public string? Milestones { get; set; }
        public string? LiveData { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            string? reply;
            if (url.Contains("/milestones?") || url.Contains("/live_data/"))
            {
                ScoreRequests.Add(url);
                reply = url.Contains("/live_data/") ? LiveData : Milestones;
            }
            else
            {
                Requests.Add(url);
                reply = pages.ElementAtOrDefault(Requests.Count - 1);
            }

            return Task.FromResult(reply is null
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage { Content = new StringContent(reply, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>Stands still until told otherwise. Waits between polls end at once.</summary>
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
