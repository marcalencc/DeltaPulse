using DeltaPulse.Api;
using DeltaPulse.Core.Odds;

namespace DeltaPulse.Tests;

public class LiveOddsViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly LiveOddsView View = new(
    [
        Price("B", "1", "Reds vs Blues", MatchOutcome.AwayWin, 0),
        Price("B", "1", "Reds vs Blues", MatchOutcome.HomeWin, 5),
        Price("A", "2", "Greens vs Golds", MatchOutcome.Draw, 0),
        Price("A", "1", "Reds vs Blues", MatchOutcome.HomeWin, 0),
    ], Now);

    [Fact]
    public void Prices_are_grouped_by_match_and_sources_stay_separate()
    {
        var page = View.Find([], null, 100, 0);

        Assert.Equal(["A/1", "A/2", "B/1"], page.Events.Select(e => $"{e.Source}/{e.EventId}"));
        var market = Assert.Single(page.Events[2].Markets);
        Assert.Equal([MatchOutcome.HomeWin, MatchOutcome.AwayWin], market.Prices.Select(p => p.Outcome));
    }

    [Fact]
    public void Filters_ignore_case_and_total_counts_every_page()
    {
        Assert.Equal(2, View.Find(["a"], null, 100, 0).Total);
        Assert.Equal(3, View.Find(["a", "b"], null, 100, 0).Total);
        Assert.Equal("2", Assert.Single(View.Find([], "gold", 100, 0).Events).EventId);

        var page = View.Find([], null, 1, 1);
        Assert.Equal(3, page.Total);
        Assert.Equal("2", Assert.Single(page.Events).EventId);
    }

    [Fact]
    public void One_match_is_found_by_source_and_id()
    {
        Assert.Equal("B", View.Get("b", "1")!.Source);
        Assert.Null(View.Get("B", "2"));
    }

    [Fact]
    public void Enabled_source_without_prices_is_still_listed() => Assert.Equal(
        [new("A", 2, 2, Now), new("B", 1, 2, Now.AddSeconds(5)), new("Silent", 0, 0, null)],
        View.GetSources(["Silent", "A"]).Sources);

    [Fact]
    public void View_is_withheld_once_it_is_too_old()
    {
        var clock = new Clock { Now = Now };
        var live = new LiveOddsView.Holder(clock);
        Assert.Null(live.Current);

        live.Replace(View);
        clock.Now = Now.AddSeconds(10);
        Assert.Same(View, live.Current);
        clock.Now = Now.AddSeconds(10.1);
        Assert.Null(live.Current);
    }

    private static EventSnapshot Price(string source, string id, string market, MatchOutcome outcome, int seconds) =>
        EventSnapshot.FromProbability(id, source, market, outcome, 0.5m, Now.AddSeconds(seconds));

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
