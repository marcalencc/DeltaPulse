using DeltaPulse.App;
using DeltaPulse.Core.Odds;

namespace DeltaPulse.Tests;

public class OddsQueriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly EventSnapshot[] Prices =
    [
        Price("B", "1", "Reds vs Blues", MatchOutcome.AwayWin, 0),
        Price("B", "1", "Reds vs Blues", MatchOutcome.HomeWin, 5),
        Price("A", "2", "Greens vs Golds", MatchOutcome.Draw, 0),
        Price("A", "1", "Reds vs Blues", MatchOutcome.HomeWin, 0),
    ];

    [Fact]
    public void Prices_are_grouped_by_match_and_sources_stay_separate()
    {
        var page = Find([], null, 100, 0);

        Assert.Equal(["A/1", "A/2", "B/1"], page.Events.Select(e => $"{e.Source}/{e.EventId}"));
        var market = Assert.Single(page.Events[2].Markets);
        Assert.Equal([MatchOutcome.HomeWin, MatchOutcome.AwayWin], market.Prices.Select(p => p.Outcome));
    }

    [Fact]
    public void Matches_are_listed_by_kickoff_with_the_score_from_the_newest_price()
    {
        EventSnapshot[] prices =
        [
            Price("A", "1", "Reds vs Blues", MatchOutcome.HomeWin, 0) with { Match = new("League", Now.AddHours(2), null) },
            Price("A", "2", "Greens vs Golds", MatchOutcome.HomeWin, 5) with { Match = new("League", Now, new(1, 0, "9'")) },
            Price("A", "2", "Greens vs Golds", MatchOutcome.Draw, 0) with { Match = new("League", Now, new(0, 0, "8'")) },
            Price("A", "0", "Whites vs Blacks", MatchOutcome.HomeWin, 0),
        ];

        var events = OddsQueries.Find(prices, Now, [], null, 100, 0).Events;

        Assert.Equal(["2", "1", "0"], events.Select(e => e.EventId));
        Assert.Equal(("League", Now, new MatchScore(1, 0, "9'")), (events[0].League, events[0].KickoffUtc, events[0].Score));
    }

    [Fact]
    public void Filters_ignore_case_and_total_counts_every_page()
    {
        Assert.Equal(2, Find(["a"], null, 100, 0).Total);
        Assert.Equal(3, Find(["a", "b"], null, 100, 0).Total);
        Assert.Equal("2", Assert.Single(Find([], "gold", 100, 0).Events).EventId);

        var page = Find([], null, 1, 1);
        Assert.Equal(3, page.Total);
        Assert.Equal("2", Assert.Single(page.Events).EventId);
    }

    [Fact]
    public void One_match_is_found_by_source_and_id()
    {
        var match = OddsQueries.Get(Prices, "b", "1");
        Assert.Equal("B", match!.Source);
        Assert.Equal(2, Assert.Single(match.Markets).Prices.Count);
        Assert.Null(OddsQueries.Get(Prices, "B", "2"));
    }

    [Fact]
    public void Enabled_source_without_prices_is_still_listed() => Assert.Equal(
        [new("A", 2, 2, Now), new("B", 1, 2, Now.AddSeconds(5)), new("Silent", 0, 0, null)],
        OddsQueries.GetSources(Prices, Now, ["Silent", "A"]).Sources);

    private static LiveEventsResponse Find(string[] sources, string? search, int limit, int offset) =>
        OddsQueries.Find(Prices, Now, sources, search, limit, offset);

    private static EventSnapshot Price(string source, string id, string market, MatchOutcome outcome, int seconds) =>
        EventSnapshot.FromProbability(id, source, market, outcome, 0.5m, Now.AddSeconds(seconds));
}
