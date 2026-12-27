using DeltaPulse.Core.Odds;

namespace DeltaPulse.Core.Sources.Mock;

/// <summary>Random-walks match-result odds for made-up soccer fixtures. Not thread-safe.</summary>
public sealed class MockOddsGenerator(int seed)
{
    /// <summary>The three implied probabilities add up to this, like a real bookmaker's margin.</summary>
    private const double Overround = 1.05;
    private const double RepeatChance = 0.2;

    private static readonly MatchOutcome[] Outcomes = Enum.GetValues<MatchOutcome>();
    private static readonly string[] Teams =
    [
        "Northgate FC", "Riverton United", "Harbour City", "Eastfield Rovers",
        "Kingsmoor Town", "Westbrook Athletic", "Silverdale FC", "Oakhurst Wanderers",
        "Redcliff Albion", "Lakeside Rangers", "Stonebridge FC", "Fairview County",
        "Ashford Vale", "Millbrook City", "Highmoor United", "Bayview Sporting",
    ];

    private readonly Random _random = new(seed);
    private readonly double[][] _weights = CreateWeights(seed);
    private int _fixture;
    private int _nextOutcome;

    public static int FixtureCount => Teams.Length / 2;

    /// <summary>Returns one price. Each fixture's three outcomes come out together, in order.</summary>
    public EventSnapshot Next(DateTimeOffset timestamp)
    {
        if (_nextOutcome == 0)
        {
            _fixture = _random.Next(FixtureCount);
            // Some updates repeat the last price, as real feeds do, to exercise deduplication.
            if (_random.NextDouble() >= RepeatChance)
                Move(_weights[_fixture]);
        }

        var weights = _weights[_fixture];
        var probability = (decimal)(weights[_nextOutcome] / weights.Sum() * Overround);
        var snapshot = EventSnapshot.FromProbability(
            $"mock-{_fixture + 1:000}",
            MockOddsSource.SourceName,
            $"{Teams[_fixture * 2]} vs {Teams[_fixture * 2 + 1]}: Match result",
            Outcomes[_nextOutcome],
            probability,
            timestamp);

        _nextOutcome = (_nextOutcome + 1) % Outcomes.Length;
        return snapshot;
    }

    // Clamping the weights keeps every probability well inside 0-1.
    private void Move(double[] weights)
    {
        for (var i = 0; i < weights.Length; i++)
            weights[i] = Math.Clamp(weights[i] * (1 + (_random.NextDouble() - 0.5) * 0.04), 0.1, 1.0);
    }

    private static double[][] CreateWeights(int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, FixtureCount)
            .Select(_ => Outcomes.Select(_ => 0.2 + random.NextDouble() * 0.6).ToArray())
            .ToArray();
    }
}
