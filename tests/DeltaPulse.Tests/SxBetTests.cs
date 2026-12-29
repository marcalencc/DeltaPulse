using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources;
using DeltaPulse.Core.Sources.SxBet;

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

    private static SxBetOddsSource CreateSxBet(FakeApi api, DateTimeOffset now) => new(
        new HttpClient(api) { BaseAddress = SxBetOddsSource.BaseAddress }, Options.Create(new SxBetOptions { ApiKey = "secret" }),
        new PollClock(now, api.PollEnded), NullLogger<SxBetOddsSource>.Instance);

    private static Task<List<EventSnapshot>> ReadSxBetAsync(FakeApi api, DateTimeOffset now) =>
        ReadPollAsync(CreateSxBet(api, now), api);

    /// <summary>Reads the prices of one poll.</summary>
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

    /// <summary>Stands still, and ends the test when the source starts waiting for its next poll.</summary>
    private sealed class PollClock(DateTimeOffset now, CancellationTokenSource pollEnded) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            pollEnded.Cancel();
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    private sealed class FakeApi(Func<string, string?> reply) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public List<string> Keys { get; } = [];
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
