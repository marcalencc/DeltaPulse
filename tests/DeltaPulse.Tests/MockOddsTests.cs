using System.Diagnostics;
using Microsoft.Extensions.Options;
using DeltaPulse.Collector.Sources.Mock;

namespace DeltaPulse.Tests;

public class MockOddsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Same_seed_gives_the_same_prices()
    {
        var first = new MockOddsGenerator(7);
        var second = new MockOddsGenerator(7);
        for (var i = 0; i < 1000; i++)
            Assert.Equal(first.Next(Now), second.Next(Now));
    }

    [Fact]
    public void Each_match_has_three_outcomes_with_a_bookmaker_margin()
    {
        var generator = new MockOddsGenerator(1);
        for (var i = 0; i < 5000; i++)
        {
            var prices = new[] { generator.Next(Now), generator.Next(Now), generator.Next(Now) };
            Assert.Single(prices.Select(p => p.EventId).Distinct());
            Assert.Equal(3, prices.Select(p => p.Outcome).Distinct().Count());
            Assert.InRange(prices.Sum(p => p.ImpliedProbability), 1.049m, 1.051m);
        }
    }

    [Fact]
    public void Some_matches_are_always_live_and_some_still_to_come()
    {
        for (var hour = 0; hour < 24; hour++)
        {
            var now = Now.AddHours(hour);
            var generator = new MockOddsGenerator(1);
            var matches = Enumerable.Range(0, 500).Select(_ => generator.Next(now)).DistinctBy(p => p.EventId).Select(p => p.Match!).ToList();

            Assert.Contains(matches, m => m.Score?.Clock?.EndsWith('\'') == true);
            Assert.Contains(matches, m => m.Score is null && m.KickoffUtc > now);
            Assert.All(matches, m => Assert.Equal(m.KickoffUtc <= now, m.Score is not null));
        }
    }

    [Fact]
    public async Task Stream_keeps_to_the_highest_configured_rate()
    {
        var source = new MockOddsSource(Options.Create(new MockOddsOptions { TicksPerSecond = 2000 }), TimeProvider.System);
        using var stop = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var count = 0;
        await foreach (var _ in source.StreamAsync(stop.Token))
        {
            if (++count == 4000)
                break;
        }

        Assert.InRange(clock.Elapsed.TotalSeconds, 1.9, 3.0);
    }
}
