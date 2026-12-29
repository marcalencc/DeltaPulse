using DeltaPulse.Core.Odds;

namespace DeltaPulse.Api;

/// <summary>Turns the prices read from the store into the shapes the API returns.</summary>
public static class OddsQueries
{
    /// <param name="sources">Source names in any case. Empty means all.</param>
    /// <param name="search">Text to look for in the market name, in any case.</param>
    public static LiveEventsResponse Find(
        IEnumerable<EventSnapshot> prices, DateTimeOffset asOf,
        IReadOnlyCollection<string> sources, string? search, int limit, int offset)
    {
        var matches = prices
            .Where(p => sources.Count == 0 || sources.Contains(p.Source, StringComparer.OrdinalIgnoreCase))
            .GroupBy(p => (p.Source, p.EventId))
            .Where(match => string.IsNullOrEmpty(search) ||
                match.Any(p => p.MarketName.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(match => match.Key.Source, StringComparer.Ordinal)
            .ThenBy(match => Info(match)?.KickoffUtc ?? DateTimeOffset.MaxValue)
            .ThenBy(match => match.Key.EventId, StringComparer.Ordinal)
            .ToList();

        // Only the requested page is built.
        return new(asOf, matches.Count, limit, offset, [.. matches.Skip(offset).Take(limit).Select(ToEvent)]);
    }

    public static LiveEvent? Get(IEnumerable<EventSnapshot> prices, string source, string eventId) => prices
        .Where(p => p.EventId == eventId && p.Source.Equals(source, StringComparison.OrdinalIgnoreCase))
        .GroupBy(p => (p.Source, p.EventId))
        .Select(ToEvent)
        .FirstOrDefault();

    /// <param name="enabled">Sources that are switched on. Listed even when they have no live prices.</param>
    public static SourcesResponse GetSources(
        IEnumerable<EventSnapshot> prices, DateTimeOffset asOf, IEnumerable<string> enabled)
    {
        var live = prices.ToLookup(p => p.Source);
        return new(asOf,
        [
            .. live.Select(source => source.Key).Union(enabled).Order(StringComparer.Ordinal).Select(name =>
                new SourceStatus(
                    name,
                    live[name].Select(p => p.EventId).Distinct().Count(),
                    live[name].Count(),
                    live[name].Max(p => (DateTimeOffset?)p.TimestampUtc))),
        ]);
    }

    /// <summary>From the newest price, because a price that stopped updating holds an old score.</summary>
    private static MatchInfo? Info(IEnumerable<EventSnapshot> match) => match.MaxBy(p => p.TimestampUtc)!.Match;

    private static LiveEvent ToEvent(IGrouping<(string Source, string EventId), EventSnapshot> match)
    {
        var info = Info(match);
        return new(match.Key.Source, match.Key.EventId, info?.League, info?.KickoffUtc, info?.Score,
        [
            .. match
                .GroupBy(p => p.MarketName)
                .OrderBy(market => market.Key, StringComparer.Ordinal)
                .Select(market => new LiveMarket(market.Key,
                [
                    .. market
                        .OrderBy(p => p.Outcome)
                        .Select(p => new LivePrice(p.Outcome, p.DecimalOdds, p.ImpliedProbability, p.TimestampUtc)),
                ])),
        ]);
    }
}
