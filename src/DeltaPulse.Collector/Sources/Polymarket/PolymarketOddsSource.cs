using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.Polymarket;

/// <summary>
/// Match-result prices from Polymarket's public Gamma API, which needs no sign-in.
/// </summary>
public sealed partial class PolymarketOddsSource(HttpClient http, IOptions<PolymarketOptions> options, TimeProvider time)
    : PollingOddsSource(options.Value.PollInterval, time)
{
    public const string SourceName = "Polymarket";
    public static readonly Uri BaseAddress = new("https://gamma-api.polymarket.com/");

    private const string SoccerTagId = "100350";
    private const int PageSize = 100; // The API's maximum.
    private const int MaxPages = 100; // Guards against a cursor that never ends.

    /// <summary>Long enough to keep a match listed until it finishes, including a late start.</summary>
    private static readonly TimeSpan LongestMatch = TimeSpan.FromHours(4);

    private readonly TimeProvider _time = time;

    public override string Name => SourceName;

    protected override async Task<IReadOnlyList<EventSnapshot>> FetchAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        // A soccer market's end date is its kick-off time.
        var query = $"markets/keyset?tag_id={SoccerTagId}&sports_market_types=moneyline&closed=false&limit={PageSize}" +
            $"&order=endDate&ascending=true&end_date_min={Format(now - LongestMatch)}" +
            $"&end_date_max={Format(now.AddDays(options.Value.DaysAhead))}";

        var snapshots = new List<EventSnapshot>();
        string? cursor = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var url = cursor is null ? query : $"{query}&after_cursor={Uri.EscapeDataString(cursor)}";
            var page = await http.GetFromJsonAsync(url, PolymarketJsonContext.Default.PolymarketPage, cancellationToken)
                ?? throw new InvalidDataException("Polymarket sent an empty response.");

            // Stamped with the time we saw the price: Polymarket gives no time for the quote itself.
            var seen = _time.GetUtcNow();
            snapshots.AddRange(page.Markets.Select(market => ToSnapshot(market, seen)).OfType<EventSnapshot>());

            cursor = page.NextCursor;
            if (string.IsNullOrEmpty(cursor))
                return snapshots;
        }

        throw new InvalidDataException($"Polymarket sent more than {MaxPages} pages.");
    }

    private EventSnapshot? ToSnapshot(PolymarketMarket market, DateTimeOffset seen)
    {
        if (!market.AcceptingOrders || market.BestAsk is not { } ask || !options.Value.IsUsable(market.BestBid, ask) ||
            market.Events is not [var match, ..] || match.Ended == true || match.Title.Split(" vs. ") is not [var home, var away])
            return null;

        MatchOutcome outcome;
        if (market.GroupItemTitle == home)
            outcome = MatchOutcome.HomeWin;
        else if (market.GroupItemTitle == away)
            outcome = MatchOutcome.AwayWin;
        else if (market.GroupItemTitle?.StartsWith("Draw", StringComparison.Ordinal) == true)
            outcome = MatchOutcome.Draw;
        else
            return null;

        return EventSnapshot.FromProbability(
            match.Id, SourceName, $"{home} vs {away}: Match result", outcome, ask, seen, ToMatchInfo(match));
    }

    private static MatchInfo ToMatchInfo(PolymarketEvent match)
    {
        var league = match.Series is [{ Title: { } title }, ..] ? Season().Replace(title, "") : null;

        DateTimeOffset? kickoff = DateTimeOffset.TryParse(
            match.StartTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start) ? start : null;

        MatchScore? score = null;
        if (match.Live == true && match.Score?.Split('-') is [var home, var away] &&
            int.TryParse(home, NumberStyles.None, CultureInfo.InvariantCulture, out var homeGoals) &&
            int.TryParse(away, NumberStyles.None, CultureInfo.InvariantCulture, out var awayGoals))
        {
            var clock = match.Period switch
            {
                "1H" or "2H" when !string.IsNullOrEmpty(match.Elapsed) => $"{match.Elapsed}'",
                "VFT" => "FT",
                "" => null,
                _ => match.Period,
            };
            score = new(homeGoals, awayGoals, clock);
        }

        return new(league, kickoff, score);
    }

    [GeneratedRegex(@" \d{4}$")]
    private static partial Regex Season();

    private static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
