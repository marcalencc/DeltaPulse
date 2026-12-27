using DeltaPulse.Core.Odds;

namespace DeltaPulse.Tests;

public class EventSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Probability_is_converted_to_decimal_odds()
    {
        var snapshot = EventSnapshot.FromProbability("1", "S", "M", MatchOutcome.HomeWin, 0.4m, Now);
        Assert.Equal(2.5m, snapshot.DecimalOdds);
    }

    [Fact]
    public void Decimal_odds_are_converted_to_probability()
    {
        var snapshot = EventSnapshot.FromDecimalOdds("1", "S", "M", MatchOutcome.HomeWin, 3m, Now);
        Assert.Equal(0.3333m, snapshot.ImpliedProbability);
        Assert.Equal(3m, snapshot.DecimalOdds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-0.1)]
    public void Impossible_probabilities_are_rejected(double probability) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EventSnapshot.FromProbability("1", "S", "M", MatchOutcome.Draw, (decimal)probability, Now));

    [Fact]
    public void Timestamps_are_stored_in_utc()
    {
        var manila = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.FromHours(8));
        var snapshot = EventSnapshot.FromProbability("1", "S", "M", MatchOutcome.Draw, 0.5m, manila);
        Assert.Equal(TimeSpan.Zero, snapshot.TimestampUtc.Offset);
        Assert.Equal(Now, snapshot.TimestampUtc);
    }
}
