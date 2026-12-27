using System.Diagnostics;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Sources.Mock;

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
