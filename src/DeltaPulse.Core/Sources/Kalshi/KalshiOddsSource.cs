using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Core.Sources.Polling;

namespace DeltaPulse.Core.Sources.Kalshi;

/// <summary>
/// Match-result prices from Kalshi's public market data API, which needs no sign-in.
/// Docs: https://docs.kalshi.com/api-reference/events/get-events
/// </summary>
public sealed class KalshiOddsSource(HttpClient http, IOptions<KalshiOptions> options, TimeProvider time)
    : PollingOddsSource(options.Value.PollInterval, time)
{
    public const string SourceName = "Kalshi";
    public static readonly Uri BaseAddress = new("https://external-api-read.kalshi.com/trade-api/v2/");

    private const int PageSize = 200; // The API's maximum.
    private const int MaxPages = 20; // Guards against a cursor that never ends.

    private readonly TimeProvider _time = time;

    public override string Name => SourceName;

    protected override async Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken)
    {
        var snapshots = new List<EventSnapshot>();
        foreach (var series in options.Value.Series)
            await FetchSeriesAsync(series, snapshots, cancellationToken);
        return snapshots;
    }

    private async Task FetchSeriesAsync(string series, List<EventSnapshot> snapshots, CancellationToken cancellationToken)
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
                snapshots.AddRange((match.Markets ?? []).Select(market => ToSnapshot(match, market, seen)).OfType<EventSnapshot>());

            cursor = page.Cursor;
            if (string.IsNullOrEmpty(cursor))
                return;
        }

        throw new InvalidDataException($"Kalshi sent more than {MaxPages} pages for {series}.");
    }

    private EventSnapshot? ToSnapshot(KalshiEvent match, KalshiMarket market, DateTimeOffset seen)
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
            match.EventTicker, SourceName, $"{home} vs {away}: Match result", outcome, ask, seen);
    }
}
