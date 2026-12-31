using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.SxBet;

/// <summary>
/// Match-result prices and scores from SX Bet, a betting exchange. Prices need an API key.
/// Docs: https://docs.sx.bet/developers/odds
/// </summary>
public sealed class SxBetOddsSource(
    HttpClient http, IOptions<SxBetOptions> options, TimeProvider time, ILogger<SxBetOddsSource> logger)
    : PollingOddsSource(options.Value.PollInterval, time)
{
    public const string SourceName = "SX Bet";
    public const string ConfigurationName = "SxBet";
    public static readonly Uri BaseAddress = new("https://api.sx.bet/");

    private const int SoccerId = 5;
    private const int MatchResultType = 1;
    private const int MarketPageSize = 100;
    private const int MaxPages = 50; // Guards against a next page that never ends.
    private const int OddsBatchSize = 100; // The API's maximum.
    private const int ScoreBatchSize = 20; // The API's maximum.
    private const decimal OddsScale = 100_000_000_000_000_000_000m; // 10^20.

    /// <summary>Long enough to cover a match until it finishes, including a late start.</summary>
    private static readonly TimeSpan LongestMatch = TimeSpan.FromHours(4);

    /// <summary>The list of markets is large and rarely changes, so it isn't fetched on every poll.</summary>
    private static readonly TimeSpan MarketsMaxAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MarketsRetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>Scores are extra: they may hold up the prices for at most this long.</summary>
    private static readonly TimeSpan ScoresTimeout = TimeSpan.FromSeconds(5);

    private static readonly long LastPossibleTime = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    private readonly TimeProvider _time = time;

    // Replaced as a whole, and only used by the one poll that runs at a time.
    private Dictionary<string, Market> _markets = []; // By market hash.
    private DateTimeOffset _refreshMarketsAt;

    public override string Name => SourceName;

    protected override async Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        await RefreshMarketsAsync(now, cancellationToken);

        // After kick-off, offers left on a market that isn't traded live are out of date.
        var open = _markets.Values.Where(market => market.LiveEnabled || market.Kickoff > now).ToList();
        var scores = await FetchScoresAsync(open, now, cancellationToken);

        var snapshots = new List<EventSnapshot>();
        var unreadable = 0;
        foreach (var batch in open.Chunk(OddsBatchSize))
        {
            // From the bettor's side: the price is what backing that outcome costs.
            var url = $"orders-v3/odds/best?showTakerPerspective=true&marketHashes={string.Join(',', batch.Select(m => m.Hash))}";
            var page = await GetAsync(url, SxBetJsonContext.Default.Odds, cancellationToken);

            // Stamped with the time we saw the price: SX Bet gives no time for the quote itself.
            var seen = _time.GetUtcNow();
            foreach (var entry in page.BestOdds)
            {
                var odds = ReadOrNull(entry, SxBetJsonContext.Default.SxBetOdds);
                if (odds?.MarketHash is null || !IsReadable(odds.OutcomeOne) || !IsReadable(odds.OutcomeTwo))
                    unreadable++;
                else if (ToSnapshot(odds, odds.MarketHash, scores, seen) is { } snapshot)
                    snapshots.Add(snapshot);
            }
        }

        // SX Bet has probably changed its format.
        if (unreadable > 0 && snapshots.Count == 0)
            throw new InvalidDataException($"None of the prices from SX Bet can be used, and {unreadable} can't be read.");
        if (unreadable > 0)
            logger.LogWarning("Skipped {Unreadable} prices from SX Bet that can't be read", unreadable);
        return snapshots;
    }

    /// <summary>Updates the list of markets when it's due. If that fails, the old list stays in use.</summary>
    private async Task RefreshMarketsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (now < _refreshMarketsAt)
            return;

        try
        {
            _markets = await FetchMarketsAsync(cancellationToken);
            _refreshMarketsAt = now + MarketsMaxAge;
        }
        catch (Exception ex) when (_markets.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not get the list of markets from SX Bet");
            _refreshMarketsAt = now + MarketsRetryDelay;
        }
    }

    private async Task<Dictionary<string, Market>> FetchMarketsAsync(CancellationToken cancellationToken)
    {
        var query = $"markets/active?sportIds={SoccerId}&type={MatchResultType}&pageSize={MarketPageSize}";
        var markets = new Dictionary<string, Market>();
        var skipped = 0;
        string? next = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var url = next is null ? query : $"{query}&paginationKey={Uri.EscapeDataString(next)}";
            var page = await GetAsync(url, SxBetJsonContext.Default.Markets, cancellationToken);
            foreach (var listed in page.Markets)
            {
                if (ToMarket(ReadOrNull(listed, SxBetJsonContext.Default.SxBetMarket)) is { } market)
                    markets[market.Hash] = market;
                else
                    skipped++;
            }

            next = page.NextKey;
            if (!string.IsNullOrEmpty(next))
                continue;

            // SX Bet has probably changed its format, or lost its list for a moment. Failing keeps the old list in use.
            if (markets.Count == 0 && (skipped > 0 || _markets.Count > 0))
                throw new InvalidDataException($"SX Bet sent no markets that can be used, and {skipped} without all their details.");
            if (skipped > 0)
                logger.LogWarning("Skipped {Skipped} markets from SX Bet without all their details", skipped);
            return markets;
        }

        throw new InvalidDataException($"SX Bet sent more than {MaxPages} pages of markets.");
    }

    /// <summary>Null when a detail is missing, or the kick-off isn't a possible time.</summary>
    private static Market? ToMarket(SxBetMarket? listed) =>
        listed is
        {
            MarketHash: { Length: > 0 } hash, EventId: { Length: > 0 } eventId, OutcomeOneName: { } outcome,
            TeamOneName: { } home, TeamTwoName: { } away, GameTime: { } kickoff and > 0,
        } && kickoff <= LastPossibleTime
            ? new(hash, eventId, outcome, home, away, DateTimeOffset.FromUnixTimeSeconds(kickoff), listed.LiveEnabled == true, listed.LeagueLabel)
            : null;

    /// <summary>
    /// Scores of the matches that have started, by event id. Empty when SX Bet can't give them, because prices
    /// are still worth having without.
    /// </summary>
    private async Task<Dictionary<string, MatchScore>> FetchScoresAsync(
        List<Market> markets, DateTimeOffset now, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ScoresTimeout);
        try
        {
            var started = markets
                .Where(market => market.Kickoff <= now && market.Kickoff > now - LongestMatch)
                .Select(market => market.EventId)
                .Distinct();
            var scores = new Dictionary<string, MatchScore>();
            foreach (var batch in started.Chunk(ScoreBatchSize))
            {
                var url = $"live-scores?sportXEventIds={string.Join(',', batch.Select(Uri.EscapeDataString))}";
                foreach (var match in await GetAsync(url, SxBetJsonContext.Default.Scores, timeout.Token))
                {
                    if (match is { EventId: { } id, TeamOneScore: { } home, TeamTwoScore: { } away })
                        scores[id] = new(home, away, ToClock(match));
                }
            }

            return scores;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not get scores from SX Bet");
            return [];
        }
    }

    private static string? ToClock(SxBetScore match)
    {
        if (match.CurrentPeriod == "Break Time")
            return "HT";

        int? halfEnd = match.CurrentPeriod switch
        {
            "1st Half" => 45,
            "2nd Half" => 90,
            _ => null,
        };
        if (halfEnd is not { } end ||
            !int.TryParse(match.PeriodTime, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            return string.IsNullOrWhiteSpace(match.CurrentPeriod) ? null : match.CurrentPeriod;

        var minute = seconds / 60;
        return minute > end ? $"{end}+{minute - end}'" : $"{minute}'";
    }

    private EventSnapshot? ToSnapshot(SxBetOdds odds, string marketHash, Dictionary<string, MatchScore> scores, DateTimeOffset seen)
    {
        // Backing the other side at 0.55 is the same as someone buying this one at 0.45.
        if (!_markets.TryGetValue(marketHash, out var market) ||
            ToProbability(odds.OutcomeOne) is not { } ask ||
            !options.Value.IsUsable(1m - ToProbability(odds.OutcomeTwo), ask))
            return null;

        MatchOutcome outcome;
        if (market.Outcome == market.Home)
            outcome = MatchOutcome.HomeWin;
        else if (market.Outcome == market.Away)
            outcome = MatchOutcome.AwayWin;
        else if (market.Outcome == "Tie")
            outcome = MatchOutcome.Draw;
        else
            return null;

        return EventSnapshot.FromProbability(
            market.EventId, SourceName, $"{market.Home} vs {market.Away}: Match result", outcome, ask, seen,
            new(market.League, market.Kickoff, scores.GetValueOrDefault(market.EventId)));
    }

    /// <summary>A side nobody offers is readable. A price in an unexpected format isn't.</summary>
    private static bool IsReadable(SxBetOffer? offer) => offer is null || ToProbability(offer) is not null;

    private static decimal? ToProbability(SxBetOffer? offer) =>
        decimal.TryParse(offer?.PercentageOdds, NumberStyles.None, CultureInfo.InvariantCulture, out var scaled)
            ? scaled / OddsScale
            : null;

    private static T? ReadOrNull<T>(JsonElement json, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return json.Deserialize(type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<T> GetAsync<T>(string url, JsonTypeInfo<SxBetReply<T>> type, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("x-sx-api-key", options.Value.ApiKey);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync(type, cancellationToken);
        return reply is { Data: { } data } ? data : throw new InvalidDataException("SX Bet sent an empty response.");
    }

    /// <summary>A listed market with all its details.</summary>
    /// <param name="Outcome">The team this market is about, or "Tie".</param>
    private sealed record Market(
        string Hash, string EventId, string Outcome, string Home, string Away, DateTimeOffset Kickoff, bool LiveEnabled, string? League);
}
