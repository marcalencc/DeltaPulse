namespace DeltaPulse.Core.Odds;

/// <summary>The one odds format every source is converted into.</summary>
/// <param name="EventId">The source's own id for the match.</param>
/// <param name="Source">Name of the source, such as "Mock".</param>
/// <param name="MarketName">Readable match and market, such as "Northgate vs Riverton: Match result".</param>
/// <param name="Outcome">The result this price is for.</param>
/// <param name="ImpliedProbability">Between 0 and 1, exclusive.</param>
/// <param name="DecimalOdds">1 / probability.</param>
/// <param name="TimestampUtc">When the source quoted this price.</param>
/// <param name="Match">League, kick-off and score. Not part of the price: a new score alone isn't a changed price.</param>
public sealed record EventSnapshot(
    string EventId,
    string Source,
    string MarketName,
    MatchOutcome Outcome,
    decimal ImpliedProbability,
    decimal DecimalOdds,
    DateTimeOffset TimestampUtc,
    MatchInfo? Match = null)
{
    private const int Decimals = 4;

    /// <summary>Identifies one price line; a newer snapshot with the same key replaces the older one.</summary>
    public string Key() => $"{Source}|{EventId}|{MarketName}|{Outcome}";

    /// <summary>For sources that quote a probability or a 0-1 contract price.</summary>
    public static EventSnapshot FromProbability(
        string eventId, string source, string marketName, MatchOutcome outcome,
        decimal probability, DateTimeOffset timestamp, MatchInfo? match = null)
    {
        if (probability is <= 0m or >= 1m)
            throw new ArgumentOutOfRangeException(nameof(probability), probability, "Must be between 0 and 1, exclusive.");

        return new(eventId, source, marketName, outcome,
            Math.Round(probability, Decimals), Math.Round(1m / probability, Decimals), timestamp.ToUniversalTime(), match);
    }

    /// <summary>For bookmakers that quote decimal odds.</summary>
    public static EventSnapshot FromDecimalOdds(
        string eventId, string source, string marketName, MatchOutcome outcome,
        decimal decimalOdds, DateTimeOffset timestamp, MatchInfo? match = null)
    {
        if (decimalOdds <= 1m)
            throw new ArgumentOutOfRangeException(nameof(decimalOdds), decimalOdds, "Must be greater than 1.");

        return new(eventId, source, marketName, outcome,
            Math.Round(1m / decimalOdds, Decimals), Math.Round(decimalOdds, Decimals), timestamp.ToUniversalTime(), match);
    }
}
