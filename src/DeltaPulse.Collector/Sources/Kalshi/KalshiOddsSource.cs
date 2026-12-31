using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.Kalshi;

/// <summary>
/// Match-result prices, kick-off times and scores from Kalshi's public market data API, which needs no sign-in.
/// Docs: https://docs.kalshi.com/api-reference/events/get-events
/// </summary>
public sealed partial class KalshiOddsSource(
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
    private static readonly TimeSpan MatchesRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>The matches and the scores are extra: each may hold up the prices for at most this long.</summary>
    private static readonly TimeSpan ExtrasTimeout = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time = time;

    // Replaced as a whole, and only used by the one poll that runs at a time.
    private Dictionary<string, (string Id, DateTimeOffset Kickoff)> _matches = []; // By event ticker.
    private DateTimeOffset _refreshMatchesAt;

    public override string Name => SourceName;

    protected override async Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken)
    {
        await RefreshMatchesAsync(cancellationToken);
        var scores = await FetchScoresAsync(cancellationToken);
        var snapshots = new List<EventSnapshot>();
        foreach (var series in options.Value.Series)
            await FetchSeriesAsync(series, scores, snapshots, cancellationToken);
        return snapshots;
    }

    /// <summary>Updates the list of matches when it's due. If that fails, the old list stays in use.</summary>
    private async Task RefreshMatchesAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (now < _refreshMatchesAt)
            return;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ExtrasTimeout);
        try
        {
            _matches = await FetchMatchesAsync(now - LongestMatch, timeout.Token);
            _refreshMatchesAt = now + MatchesMaxAge;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not get the list of matches from Kalshi");
            _refreshMatchesAt = now + MatchesRetryDelay;
        }
    }

    /// <summary>
    /// Scores of the matches that have started, by milestone id. Empty when Kalshi can't give them, because prices
    /// are still worth having without.
    /// </summary>
    private async Task<Dictionary<string, MatchScore>> FetchScoresAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ExtrasTimeout);
        try
        {
            var now = _time.GetUtcNow();
            var started = _matches.Values
                .Where(match => match.Kickoff <= now && match.Kickoff > now - LongestMatch)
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
                    if (match is { MilestoneId: { } id, Details: { } details } && ToScore(details) is { } score)
                        scores[id] = score;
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

    private async Task<Dictionary<string, (string Id, DateTimeOffset Kickoff)>> FetchMatchesAsync(
        DateTimeOffset earliestStart, CancellationToken cancellationToken)
    {
        var from = earliestStart.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var query = $"milestones?category=Sports&type=soccer_tournament_multi_leg&minimum_start_date={from}&limit={MilestonePageSize}";
        var matches = new Dictionary<string, (string Id, DateTimeOffset Kickoff)>();
        var (usable, skipped) = (0, 0);
        string? cursor = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var url = cursor is null ? query : $"{query}&cursor={Uri.EscapeDataString(cursor)}";
            var page = await http.GetFromJsonAsync(url, KalshiJsonContext.Default.KalshiMilestonePage, cancellationToken)
                ?? throw new InvalidDataException("Kalshi sent an empty response.");

            // A match also lists its other markets, such as total goals. Only the collected ones are kept.
            foreach (var match in page.Milestones)
            {
                if (match is not { Id: { } id, StartDate: { } kickoff })
                {
                    skipped++;
                    continue;
                }

                usable++;
                foreach (var ticker in match.PrimaryEventTickers ?? [])
                {
                    if (options.Value.Series.Any(series => ticker.StartsWith($"{series}-", StringComparison.Ordinal)))
                        matches[ticker] = (id, kickoff);
                }
            }

            cursor = page.Cursor;
            if (!string.IsNullOrEmpty(cursor))
                continue;

            // Kalshi has probably changed its format. Failing keeps the old list in use.
            if (usable == 0 && skipped > 0)
                throw new InvalidDataException($"None of the {skipped} matches from Kalshi has a usable id and kick-off time.");
            if (skipped > 0)
                logger.LogWarning("Skipped {Skipped} matches from Kalshi without a usable id or kick-off time", skipped);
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
            "1st" or "2nd" when !string.IsNullOrEmpty(details.Time) => LeadingZeros().Replace(details.Time, ""),
            "Halftime" => "HT",
            "" => null,
            _ => details.Half,
        };
        return new(home, away, clock);
    }

    /// <summary>Kalshi sometimes writes "01'". The last digit stays, so "00'" becomes "0'".</summary>
    [GeneratedRegex(@"^0+(?=\d)")]
    private static partial Regex LeadingZeros();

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
                var info = _matches.TryGetValue(match.EventTicker, out var listed)
                    ? new MatchInfo(match.ProductMetadata?.Competition, listed.Kickoff, scores.GetValueOrDefault(listed.Id))
                    : new MatchInfo(match.ProductMetadata?.Competition, null, null);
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
