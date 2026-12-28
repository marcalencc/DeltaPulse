using DeltaPulse.Core.Odds;

namespace DeltaPulse.Api;

/// <param name="Total">Matches that fit the filters, on all pages.</param>
public sealed record LiveEventsResponse(
    DateTimeOffset AsOfUtc, int Total, int Limit, int Offset, IReadOnlyList<LiveEvent> Events);

/// <summary>One match at one source. The same match at another source is a separate entry.</summary>
public sealed record LiveEvent(string Source, string EventId, IReadOnlyList<LiveMarket> Markets);

/// <param name="Prices">Can lack an outcome, because sources skip unreliable prices.</param>
public sealed record LiveMarket(string Name, IReadOnlyList<LivePrice> Prices);

public sealed record LivePrice(
    MatchOutcome Outcome, decimal DecimalOdds, decimal ImpliedProbability, DateTimeOffset TimestampUtc);

public sealed record SourcesResponse(DateTimeOffset AsOfUtc, IReadOnlyList<SourceStatus> Sources);

/// <param name="LastPriceUtc">Null when the source has no live prices.</param>
public sealed record SourceStatus(string Name, int Events, int Prices, DateTimeOffset? LastPriceUtc);
