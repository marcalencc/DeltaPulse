using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources;
using DeltaPulse.Collector.Sources.SxBet;

namespace DeltaPulse.Tests;

/// <summary>Feeds the source made-up replies in SX Bet's format. Nothing here uses the network.</summary>
public class SxBetTests
{
    private static readonly DateTimeOffset Kickoff = new(2026, 12, 29, 20, 15, 0, TimeSpan.Zero);

    [Fact]
    public async Task SxBet_prices_are_what_a_bettor_pays()
    {
        var api = new FakeApi(url =>
            url.Contains("paginationKey=k2") ? """{"status":"success","data":{"markets":[]}}"""
            : url.Contains("markets/active") ? $$"""{"data":{"markets":[{{Market("0x1", "Home")}},{{Market("0x2", "Tie")}},{{Market("0x3", "Away")}}],"nextKey":"k2"} }"""
            : url.Contains("odds/best") ? Odds(("0x1", "52000000000000000000", "50000000000000000000"),
                ("0x2", "25000000000000000000", "76000000000000000000"), ("0x3", "26500000000000000000", "74000000000000000000"))
            : null);

        var prices = await ReadSxBetAsync(api, Kickoff.AddHours(-1));

        Assert.Equal([MatchOutcome.HomeWin, MatchOutcome.Draw, MatchOutcome.AwayWin], prices.Select(p => p.Outcome));
        Assert.Equal([0.52m, 0.25m, 0.265m], prices.Select(p => p.ImpliedProbability));
        Assert.All(prices, p => Assert.Equal(("L1", "SX Bet", "Home vs Away: Match result"), (p.EventId, p.Source, p.MarketName)));
        Assert.All(prices, p => Assert.Equal(new("English Premier League", Kickoff, null), p.Match));
        Assert.Contains(api.Requests, url => url.Contains("showTakerPerspective=true") && url.EndsWith("marketHashes=0x1,0x2,0x3"));
        Assert.All(api.Keys, key => Assert.Equal("secret", key));
        Assert.DoesNotContain(api.Requests, url => url.Contains("live-scores") || url.Contains("secret"));
    }

    [Theory]
    [InlineData("null", "null")] // Nobody offers either side.
    [InlineData("null", "\"50000000000000000000\"")]
    [InlineData("\"94000000000000000000\"", "\"94000000000000000000\"")] // Placeholders.
    [InlineData("\"94000000000000000000\"", "null")]
    [InlineData("\"100000000000000000000\"", "null")]
    [InlineData("\"soon\"", "null")]
    public async Task SxBet_skips_prices_that_are_not_usable(string one, string two)
    {
        var api = SxBetApi(Market("0x1", "Home") + "," + Market("0x2", "Away"),
            $$"""{"data":{"bestOdds":[{"marketHash":"0x1","outcomeOne":{{Offer(one)}},"outcomeTwo":{{Offer(two)}} },{"marketHash":"0x2","outcomeOne":{{Offer("\"50000000000000000000\"")}},"outcomeTwo":{{Offer("\"51000000000000000000\"")}} }]} }""");

        Assert.Equal(MatchOutcome.AwayWin, Assert.Single(await ReadSxBetAsync(api, Kickoff.AddHours(-1))).Outcome);
    }

    [Theory]
    [InlineData("1st Half", "2342", "39'")]
    [InlineData("1st Half", "2760", "45+1'")]
    [InlineData("2nd Half", "5009", "83'")]
    [InlineData("2nd Half", "-1", "2nd Half")]
    [InlineData("Break Time", "2700", "HT")]
    [InlineData("", "-1", null)]
    public async Task SxBet_gives_live_scores(string period, string seconds, string? clock)
    {
        var api = SxBetApi(Market("0x1", "Home"), Odds(("0x1", "50000000000000000000", "51000000000000000000")),
            $$"""{"data":[{"sportXeventId":"L1","currentPeriod":"{{period}}","periodTime":"{{seconds}}","teamOneScore":2,"teamTwoScore":1}]}""");

        var price = Assert.Single(await ReadSxBetAsync(api, Kickoff.AddHours(1)));

        Assert.Equal(new(2, 1, clock), price.Match!.Score);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"data":[{"sportXeventId":"L1","currentPeriod":5,"teamOneScore":"two","teamTwoScore":null},{"sportXeventId":7}]}""")]
    public async Task SxBet_prices_arrive_without_scores(string? scores)
    {
        var api = SxBetApi(Market("0x1", "Home"), Odds(("0x1", "50000000000000000000", "51000000000000000000")), scores);

        Assert.Null(Assert.Single(await ReadSxBetAsync(api, Kickoff.AddHours(1))).Match!.Score);
    }

    [Fact]
    public async Task SxBet_leaves_out_started_matches_that_are_not_traded_live()
    {
        var api = SxBetApi(Market("0x1", "Home", live: "false"), Odds(("0x1", "50000000000000000000", "51000000000000000000")));

        Assert.Empty(await ReadSxBetAsync(api, Kickoff.AddHours(1)));
    }

    [Theory]
    [InlineData("\"marketHash\":\"0x1\"", "\"marketHash\":null")]
    [InlineData("\"sportXeventId\":\"L1\"", "\"sportXeventId\":null")]
    [InlineData("\"sportXeventId\":\"L1\"", "\"sportXeventId\":7")]
    [InlineData("\"teamOneName\":\"Home\"", "\"teamOneName\":[]")]
    [InlineData("\"gameTime\":", "\"kickoff\":")]
    [InlineData("\"gameTime\":", "\"gameTime\":null,\"was\":")]
    [InlineData("\"gameTime\":", "\"gameTime\":\"soon\",\"was\":")]
    [InlineData("\"gameTime\":", "\"gameTime\":1798661700000,\"was\":")] // Milliseconds.
    [InlineData(null, "null")]
    [InlineData(null, "\"0x1\"")]
    public async Task SxBet_skips_a_market_without_all_its_details(string? detail, string broken)
    {
        var bad = detail is null ? broken : Market("0x1", "Home").Replace(detail, broken);
        Assert.NotEqual(Market("0x1", "Home"), bad);
        const string half = "50000000000000000000";
        var odds = Odds(("0x1", half, half), ("0x2", half, half));

        // Also after kick-off, when scores are asked for.
        foreach (var hours in new[] { -1, 1 })
            Assert.Equal(MatchOutcome.AwayWin, Assert.Single(await ReadSxBetAsync(SxBetApi($"{bad},{Market("0x2", "Away")}", odds), Kickoff.AddHours(hours))).Outcome);

        await Assert.ThrowsAsync<InvalidDataException>(() => ReadSxBetAsync(SxBetApi(bad, odds), Kickoff.AddHours(-1)));
    }

    [Theory]
    [InlineData("""{"marketHash":"0x1","outcomeOne":{"percentageOdds":50000000000000000000}}""")]
    [InlineData("""{"marketHash":"0x1","outcomeOne":{}}""")]
    [InlineData("""{"marketHash":"0x1","outcomeOne":{"percentageOdds":"half"}}""")]
    [InlineData("""{"marketHash":"0x1","outcomeOne":"50000000000000000000"}""")]
    [InlineData("""{"marketHash":"0x1","outcomeOne":{"percentageOdds":"50000000000000000000"},"outcomeTwo":"50000000000000000000"}""")]
    [InlineData("""{"marketHash":"0x1","outcomeOne":{"percentageOdds":"50000000000000000000"},"outcomeTwo":{"percentageOdds":null}}""")]
    [InlineData("""{"marketHash":null,"outcomeOne":{"percentageOdds":"50000000000000000000"}}""")]
    [InlineData("""{"hash":"0x1","outcomeOne":{"percentageOdds":"50000000000000000000"}}""")]
    [InlineData("null")]
    [InlineData("\"0x1\"")]
    public async Task SxBet_skips_a_price_it_cannot_read(string bad)
    {
        var markets = Market("0x1", "Home") + "," + Market("0x2", "Away");
        const string good = """{"marketHash":"0x2","outcomeOne":{"percentageOdds":"50000000000000000000"},"outcomeTwo":{"percentageOdds":"50000000000000000000"}}""";

        var api = SxBetApi(markets, $$"""{"data":{"bestOdds":[{{bad}},{{good}}]} }""");
        Assert.Equal(MatchOutcome.AwayWin, Assert.Single(await ReadSxBetAsync(api, Kickoff.AddHours(-1))).Outcome);
        Assert.Equal("Skipped 1 prices from SX Bet that can't be read", Assert.Single(api.Warnings));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReadSxBetAsync(SxBetApi(markets, $$"""{"data":{"bestOdds":[{{bad}}]} }"""), Kickoff.AddHours(-1)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"data":{"markets":[{"id":"new format"}]}}""")]
    [InlineData("""{"data":{"markets":[]}}""")]
    public async Task SxBet_keeps_its_markets_when_the_list_cannot_be_refreshed(string? badReply)
    {
        var lists = 0;
        var odds = Odds(("0x1", "50000000000000000000", "50000000000000000000"));
        var api = new FakeApi(url => !url.Contains("markets/active") ? odds
            : ++lists == 1 ? $$"""{"data":{"markets":[{{Market("0x1", "Home")}}]} }""" : badReply);

        // The clock moves half a minute per poll. The list is due again after 5 minutes, then a minute after failing.
        var prices = await ReadPollAsync(CreateSxBet(api, Kickoff.AddHours(-1), polls: 14), api);

        Assert.Equal(14, prices.Count);
        Assert.Equal(3, lists);
        Assert.Equal(2, api.Warnings.Count);
    }

    [Fact]
    public async Task SxBet_may_have_no_markets_at_first()
    {
        var api = SxBetApi("", "");

        Assert.Empty(await ReadSxBetAsync(api, Kickoff));
        Assert.Empty(api.Warnings);
    }

    [Fact]
    public async Task SxBet_fails_when_it_never_got_its_markets() =>
        await Assert.ThrowsAsync<HttpRequestException>(() => ReadSxBetAsync(new FakeApi(_ => null), Kickoff));

    [Fact]
    public async Task SxBet_asks_for_prices_in_batches()
    {
        var api = SxBetApi(string.Join(',', Enumerable.Range(0, 101).Select(i => Market($"0x{i}", "Home"))), """{"data":{"bestOdds":[]}}""");

        await ReadSxBetAsync(api, Kickoff.AddHours(-1));

        Assert.Equal([100, 1], api.Requests.Where(url => url.Contains("odds/best")).Select(url => url.Split("Hashes=")[1].Split(',').Length));
    }

    [Fact]
    public void SxBet_that_is_on_without_its_key_says_so()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sources:SxBet:Enabled"] = "true",
        }).Build();
        using var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System)
            .AddSxBetOddsSource(configuration).BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(() => services.GetServices<IOddsSource>().ToList());

        Assert.Contains("Sources:SxBet:ApiKey is not set", error.Message);
    }

    private static string Market(string hash, string outcome, string live = "true") => $$"""
        {"marketHash":"{{hash}}","outcomeOneName":"{{outcome}}","teamOneName":"Home","teamTwoName":"Away","gameTime":{{Kickoff.ToUnixTimeSeconds()}},
        "sportXeventId":"L1","leagueLabel":"English Premier League","liveEnabled":{{live}}}
        """;

    private static string Offer(string odds) => odds == "null" ? "null" : $$"""{"percentageOdds":{{odds}},"size":"1000000"}""";

    private static string Odds(params (string Hash, string One, string Two)[] markets) =>
        $$"""{"data":{"bestOdds":[{{string.Join(',', markets.Select(m => $$"""{"marketHash":"{{m.Hash}}","outcomeOne":{{Offer($"\"{m.One}\"")}},"outcomeTwo":{{Offer($"\"{m.Two}\"")}} }"""))}}]} }""";

    private static FakeApi SxBetApi(string markets, string odds, string? scores = null) => new(url =>
        url.Contains("markets/active") ? $$"""{"data":{"markets":[{{markets}}]} }""" : url.Contains("odds/best") ? odds : scores);

    private static SxBetOddsSource CreateSxBet(FakeApi api, DateTimeOffset now, int polls = 1) => new(
        new HttpClient(api) { BaseAddress = SxBetOddsSource.BaseAddress }, Options.Create(new SxBetOptions { ApiKey = "secret" }),
        new PollClock(now, polls, api.PollEnded), new WarningLog(api.Warnings));

    private static Task<List<EventSnapshot>> ReadSxBetAsync(FakeApi api, DateTimeOffset now) =>
        ReadPollAsync(CreateSxBet(api, now), api);

    /// <summary>Reads the prices of every poll the source's clock allows.</summary>
    private static async Task<List<EventSnapshot>> ReadPollAsync(IOddsSource source, FakeApi api)
    {
        var prices = new List<EventSnapshot>();
        try
        {
            await foreach (var price in source.StreamAsync(api.PollEnded.Token))
                prices.Add(price);
        }
        catch (OperationCanceledException) when (api.PollEnded.IsCancellationRequested)
        {
        }

        return prices;
    }

    /// <summary>Moves only while the source waits for its next poll, and ends the test after the last one.</summary>
    private sealed class PollClock(DateTimeOffset now, int polls, CancellationTokenSource pollEnded) : TimeProvider
    {
        private DateTimeOffset _now = now;
        private int _left = polls;

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _now += dueTime;
            if (--_left == 0)
                pollEnded.Cancel();
            return base.CreateTimer(callback, state, _left == 0 ? dueTime : TimeSpan.Zero, period);
        }
    }

    private sealed class WarningLog(List<string> warnings) : ILogger<SxBetOddsSource>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
                warnings.Add(formatter(state, exception));
        }
    }

    private sealed class FakeApi(Func<string, string?> reply) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public List<string> Keys { get; } = [];
        public List<string> Warnings { get; } = [];
        public CancellationTokenSource PollEnded { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if (request.Headers.TryGetValues("x-sx-api-key", out var key))
                Keys.AddRange(key);
            var body = reply(url);
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? "", Encoding.UTF8, "application/json"),
            });
        }
    }
}
