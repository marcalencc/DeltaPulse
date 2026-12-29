using DeltaPulse.Core.Odds;

namespace DeltaPulse.Api;

/// <param name="Total">Matches that fit the filters, on all pages.</param>
public sealed record LiveEventsResponse(
    DateTimeOffset AsOfUtc, int Total, int Limit, int Offset, IReadOnlyList<LiveEvent> Events);

/// <summary>One match at one source. The same match at another source is a separate entry.</summary>
/// <param name="League">As the source names it. Null when it doesn't say, like the kick-off time.</param>
/// <param name="Score">Null before the match starts, or when the source has no score for it.</param>
public sealed record LiveEvent(
    string Source, string EventId, string? League, DateTimeOffset? KickoffUtc, MatchScore? Score,
    IReadOnlyList<LiveMarket> Markets);

/// <param name="Prices">Can lack an outcome, because sources skip unreliable prices.</param>
public sealed record LiveMarket(string Name, IReadOnlyList<LivePrice> Prices);

public sealed record LivePrice(
    MatchOutcome Outcome, decimal DecimalOdds, decimal ImpliedProbability, DateTimeOffset TimestampUtc);

public sealed record SourcesResponse(DateTimeOffset AsOfUtc, IReadOnlyList<SourceStatus> Sources);

/// <param name="LastPriceUtc">Null when the source has no live prices.</param>
public sealed record SourceStatus(string Name, int Events, int Prices, DateTimeOffset? LastPriceUtc);
