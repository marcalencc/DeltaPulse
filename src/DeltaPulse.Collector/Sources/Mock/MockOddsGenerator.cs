using DeltaPulse.Core.Odds;

namespace DeltaPulse.Collector.Sources.Mock;

/// <summary>
/// Random-walks match-result odds for made-up soccer fixtures, with made-up scores that don't affect the odds.
/// Not thread-safe.
/// </summary>
public sealed class MockOddsGenerator(int seed)
{
    /// <summary>The three implied probabilities add up to this, like a real bookmaker's margin.</summary>
    private const double Overround = 1.05;
    private const double RepeatChance = 0.2;

    /// <summary>Each fixture is played again this often, so that some are always under way.</summary>
    private static readonly TimeSpan ReplayEvery = TimeSpan.FromHours(4);
    private static readonly TimeSpan KickoffGap = TimeSpan.FromMinutes(30);

    private static readonly string[] Leagues = ["Mock Premier League", "Mock Championship"];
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
    private MatchInfo? _match;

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
            _match = CreateMatch(_fixture, timestamp);
        }

        var weights = _weights[_fixture];
        var probability = (decimal)(weights[_nextOutcome] / weights.Sum() * Overround);
        var snapshot = EventSnapshot.FromProbability(
            $"mock-{_fixture + 1:000}",
            MockOddsSource.SourceName,
            $"{Teams[_fixture * 2]} vs {Teams[_fixture * 2 + 1]}: Match result",
            Outcomes[_nextOutcome],
            probability,
            timestamp,
            _match);

        _nextOutcome = (_nextOutcome + 1) % Outcomes.Length;
        return snapshot;
    }

    private static MatchInfo CreateMatch(int fixture, DateTimeOffset now)
    {
        // The replay that is nearest: it ends less than half a cycle ago or starts within half a cycle.
        var first = DateTimeOffset.UnixEpoch + fixture * KickoffGap;
        var kickoff = first + Math.Round((now - first) / ReplayEvery) * ReplayEvery;
        var minute = (int)Math.Floor((now - kickoff).TotalMinutes);
        var (played, clock) = minute switch
        {
            < 0 => (0, null),
            < 45 => (minute, $"{minute + 1}'"),
            < 60 => (45, "HT"),
            < 105 => (minute - 15, $"{minute - 14}'"),
            _ => (90, "FT"),
        };

        // One goal every so many minutes, different for each team.
        var score = clock is null ? null : new MatchScore(played / (25 + fixture * 7), played / (70 - fixture * 6), clock);
        return new(Leagues[fixture % Leagues.Length], kickoff, score);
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
