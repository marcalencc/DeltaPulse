using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources.Polling;

namespace DeltaPulse.Core.Sources.Kalshi;

/// <summary>
/// Match-result prices, kick-off times and scores from Kalshi's public market data API, which needs no sign-in.
/// Docs: https://docs.kalshi.com/api-reference/events/get-events
/// </summary>
public sealed class KalshiOddsSource(
    HttpClient http, IOptions<KalshiOptions> options, TimeProvider time, ILogger<KalshiOddsSource> logger)
    : PollingOddsSource(options.Value.PollInterval, time)
{
    public const string SourceName = "Kalshi";
    public static readonly Uri BaseAddress = new("https://external-api-read.kalshi.com/trade-api/v2/");

    private const int PageSize = 200; // The API's maximum.
    private const int MaxPages = 20; // Guards against a cursor that never ends.

    private const int MilestonePageSize = 500; // The API's maximum.
    private const int LiveDataBatchSize = 100; // The API's maximum.

    /// <summary>Long enough to cover a match until it finishes, including a late start.</summary>
    private static readonly TimeSpan LongestMatch = TimeSpan.FromHours(4);

    /// <summary>The list of matches is large and rarely changes, so it isn't fetched on every poll.</summary>
    private static readonly TimeSpan MatchesMaxAge = TimeSpan.FromMinutes(10);

    /// <summary>Scores are extra: they may not hold up the prices for longer than this.</summary>
    private static readonly TimeSpan ScoresTimeout = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time = time;

    // Replaced as a whole, and only used by the one poll that runs at a time.
    private Dictionary<string, KalshiMilestone> _matches = []; // By event ticker.
    private DateTimeOffset _matchesExpire;

    public override string Name => SourceName;

    protected override async Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken)
    {
        var scores = await FetchScoresAsync(cancellationToken);
        var snapshots = new List<EventSnapshot>();
        foreach (var series in options.Value.Series)
            await FetchSeriesAsync(series, scores, snapshots, cancellationToken);
        return snapshots;
    }

    /// <summary>
    /// Scores of the matches that have started, by milestone id. Also keeps the kick-off times up to date.
    /// Empty when Kalshi can't give them, because prices are still worth having without.
    /// </summary>
    private async Task<Dictionary<string, MatchScore>> FetchScoresAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ScoresTimeout);
        try
        {
            var now = _time.GetUtcNow();
            if (now >= _matchesExpire)
            {
                _matches = await FetchMatchesAsync(now - LongestMatch, timeout.Token);
                _matchesExpire = now + MatchesMaxAge;
            }

            var started = _matches.Values
                .Where(match => match.StartDate <= now && match.StartDate > now - LongestMatch)
                .Select(match => match.Id)
                .Distinct();
            var scores = new Dictionary<string, MatchScore>();
            foreach (var batch in started.Chunk(LiveDataBatchSize))
            {
                var url = "live_data/batch?" + string.Join('&', batch.Select(id => $"milestone_ids={Uri.EscapeDataString(id)}"));
                var page = await http.GetFromJsonAsync(url, KalshiJsonContext.Default.KalshiLiveDataPage, timeout.Token)
                    ?? throw new InvalidDataException("Kalshi sent an empty response.");
                foreach (var match in page.LiveDatas)
                {
                    if (ToScore(match.Details) is { } score)
                        scores[match.MilestoneId] = score;
                }
            }

            return scores;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not get scores from Kalshi");
            return [];
        }
    }

    private async Task<Dictionary<string, KalshiMilestone>> FetchMatchesAsync(
        DateTimeOffset earliestStart, CancellationToken cancellationToken)
    {
        var from = earliestStart.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var query = $"milestones?category=Sports&type=soccer_tournament_multi_leg&minimum_start_date={from}&limit={MilestonePageSize}";
        var matches = new Dictionary<string, KalshiMilestone>();
        string? cursor = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var url = cursor is null ? query : $"{query}&cursor={Uri.EscapeDataString(cursor)}";
            var page = await http.GetFromJsonAsync(url, KalshiJsonContext.Default.KalshiMilestonePage, cancellationToken)
                ?? throw new InvalidDataException("Kalshi sent an empty response.");

            // A match also lists its other markets, such as total goals. Only the collected ones are kept.
            foreach (var match in page.Milestones)
            {
                foreach (var ticker in match.PrimaryEventTickers ?? [])
                {
                    if (options.Value.Series.Any(series => ticker.StartsWith($"{series}-", StringComparison.Ordinal)))
                        matches[ticker] = match with { PrimaryEventTickers = null };
                }
            }

            cursor = page.Cursor;
            if (string.IsNullOrEmpty(cursor))
                return matches;
        }

        throw new InvalidDataException($"Kalshi sent more than {MaxPages} pages of matches.");
    }

    private static MatchScore? ToScore(KalshiLiveDetails details)
    {
        if (details.Status is not ("live" or "closed") ||
            details is not { HomeSameGameScore: { } home, AwaySameGameScore: { } away })
            return null;

        var clock = details.Half switch
        {
            "1st" or "2nd" when !string.IsNullOrEmpty(details.Time) => details.Time.TrimStart('0'), // Sometimes "01'".
            "Halftime" => "HT",
            _ => details.Half,
        };
        return new(home, away, clock);
    }

    private async Task FetchSeriesAsync(
        string series, Dictionary<string, MatchScore> scores, List<EventSnapshot> snapshots, CancellationToken cancellationToken)
    {
        var query = $"events?series_ticker={Uri.EscapeDataString(series)}&status=open&with_nested_markets=true&limit={PageSize}";
        string? cursor = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var url = cursor is null ? query : $"{query}&cursor={Uri.EscapeDataString(cursor)}";
            var page = await http.GetFromJsonAsync(url, KalshiJsonContext.Default.KalshiPage, cancellationToken)
                ?? throw new InvalidDataException("Kalshi sent an empty response.");

            // Stamped with the time we saw the price: Kalshi gives no time for the quote itself.
            var seen = _time.GetUtcNow();
            foreach (var match in page.Events)
            {
                var milestone = _matches.GetValueOrDefault(match.EventTicker);
                var info = new MatchInfo(match.ProductMetadata?.Competition, milestone?.StartDate,
                    milestone is null ? null : scores.GetValueOrDefault(milestone.Id));
                snapshots.AddRange((match.Markets ?? []).Select(market => ToSnapshot(match, market, info, seen)).OfType<EventSnapshot>());
            }

            cursor = page.Cursor;
            if (string.IsNullOrEmpty(cursor))
                return;
        }

        throw new InvalidDataException($"Kalshi sent more than {MaxPages} pages for {series}.");
    }

    private EventSnapshot? ToSnapshot(KalshiEvent match, KalshiMarket market, MatchInfo info, DateTimeOffset seen)
    {
        if (market.Status != "active" || market.YesAskDollars is not { } ask ||
            !options.Value.IsUsable(market.YesBidDollars, ask) ||
            match.Title.Split(" vs ") is not [var home, var away])
            return null;

        MatchOutcome outcome;
        if (market.YesSubTitle == home)
            outcome = MatchOutcome.HomeWin;
        else if (market.YesSubTitle == away)
            outcome = MatchOutcome.AwayWin;
        else if (market.YesSubTitle == "Tie")
            outcome = MatchOutcome.Draw;
        else
            return null;

        return EventSnapshot.FromProbability(
            match.EventTicker, SourceName, $"{home} vs {away}: Match result", outcome, ask, seen, info);
    }
}
