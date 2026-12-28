using DeltaPulse.Core.Odds;

namespace DeltaPulse.Api;

/// <summary>Every live price at one moment, grouped by match. Never changes, so any number of requests can share it.</summary>
public sealed class LiveOddsView
{
    private readonly DateTimeOffset _asOf;
    private readonly LiveEvent[] _events;

    public LiveOddsView(IEnumerable<EventSnapshot> snapshots, DateTimeOffset asOf)
    {
        _asOf = asOf;
        _events =
        [
            .. snapshots
                .GroupBy(s => (s.Source, s.EventId))
                .OrderBy(match => match.Key.Source, StringComparer.Ordinal)
                .ThenBy(match => match.Key.EventId, StringComparer.Ordinal)
                .Select(match => new LiveEvent(match.Key.Source, match.Key.EventId,
                [
                    .. match
                        .GroupBy(s => s.MarketName)
                        .OrderBy(market => market.Key, StringComparer.Ordinal)
                        .Select(market => new LiveMarket(market.Key,
                        [
                            .. market
                                .OrderBy(s => s.Outcome)
                                .Select(s => new LivePrice(s.Outcome, s.DecimalOdds, s.ImpliedProbability, s.TimestampUtc)),
                        ])),
                ])),
        ];
    }

    /// <param name="sources">Source names in any case. Empty means all.</param>
    /// <param name="search">Text to look for in the market name, in any case.</param>
    public LiveEventsResponse Find(IReadOnlyCollection<string> sources, string? search, int limit, int offset)
    {
        var matches = _events.Where(e =>
            (sources.Count == 0 || sources.Contains(e.Source, StringComparer.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(search) ||
                e.Markets.Any(m => m.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))).ToList();

        return new(_asOf, matches.Count, limit, offset, [.. matches.Skip(offset).Take(limit)]);
    }

    public LiveEvent? Get(string source, string eventId) => Array.Find(_events, e =>
        e.EventId == eventId && e.Source.Equals(source, StringComparison.OrdinalIgnoreCase));

    /// <param name="enabled">Sources that are switched on. Listed even when they have no live prices.</param>
    public SourcesResponse GetSources(IEnumerable<string> enabled)
    {
        var live = _events.ToLookup(e => e.Source);
        return new(_asOf,
        [
            .. live.Select(source => source.Key).Union(enabled).Order(StringComparer.Ordinal).Select(name =>
            {
                var prices = live[name].SelectMany(e => e.Markets).SelectMany(m => m.Prices).ToList();
                return new SourceStatus(
                    name, live[name].Count(), prices.Count, prices.Max(p => (DateTimeOffset?)p.TimestampUtc));
            }),
        ]);
    }

    /// <summary>Shared by requests and the refresher, which swaps in a whole new view at once.</summary>
    public sealed class Holder(TimeProvider time)
    {
        /// <summary>After this long without a refresh, the odds are too old to show as live.</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);

        private volatile LiveOddsView? _view;

        /// <summary>Null before the first refresh, and when the last one is too old.</summary>
        public LiveOddsView? Current =>
            _view is { } view && time.GetUtcNow() - view._asOf <= MaxAge ? view : null;

        public void Replace(LiveOddsView view) => _view = view;
    }
}
