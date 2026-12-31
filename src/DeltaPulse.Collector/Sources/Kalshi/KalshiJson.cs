using System.Text.Json;
using System.Text.Json.Serialization;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.Kalshi;

// Only the fields we use.
internal sealed record KalshiPage(KalshiEvent[] Events, string? Cursor);

/// <param name="Title">"Home vs Away".</param>
internal sealed record KalshiEvent(
    string EventTicker, string Title, KalshiMarket[]? Markets,
    [property: JsonConverter(typeof(OptionalConverter<KalshiEventMetadata>))] KalshiEventMetadata? ProductMetadata);

/// <param name="Competition">The league, such as "La Liga".</param>
internal sealed record KalshiEventMetadata(string? Competition);

/// <param name="YesSubTitle">The team this Yes/No market is about, or "Tie".</param>
/// <param name="YesBidDollars">Highest price someone will pay for Yes. 0 when there are no buyers.</param>
/// <param name="YesAskDollars">Cheapest price at which Yes can be bought, from 0 to 1. Sent as text.</param>
internal sealed record KalshiMarket(string YesSubTitle, string Status, decimal? YesBidDollars, decimal? YesAskDollars);

internal sealed record KalshiMilestonePage(KalshiMilestone[] Milestones, string? Cursor);

/// <summary>A match, which Kalshi keeps apart from the events people trade on.</summary>
/// <param name="StartDate">Kick-off. The times on Kalshi's markets are about three hours later.</param>
internal sealed record KalshiMilestone(
    string? Id,
    [property: JsonConverter(typeof(OptionalConverter<DateTimeOffset?>))] DateTimeOffset? StartDate,
    string[]? PrimaryEventTickers);

internal sealed record KalshiLiveDataPage(KalshiLiveData[] LiveDatas);

internal sealed record KalshiLiveData(
    string? MilestoneId,
    [property: JsonConverter(typeof(OptionalConverter<KalshiLiveDetails>))] KalshiLiveDetails? Details);

/// <param name="Status">"live" while playing, "closed" afterwards.</param>
/// <param name="Half">"1st", "Halftime", "2nd", "FT" and so on.</param>
/// <param name="Time">The minute, such as "28'" or "45+2'".</param>
internal sealed record KalshiLiveDetails(
    string? Status, string? Half, string? Time, int? HomeSameGameScore, int? AwaySameGameScore);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(KalshiPage))]
[JsonSerializable(typeof(KalshiMilestonePage))]
[JsonSerializable(typeof(KalshiLiveDataPage))]
[JsonSerializable(typeof(KalshiEventMetadata))]
[JsonSerializable(typeof(KalshiLiveDetails))]
[JsonSerializable(typeof(DateTimeOffset?))]
internal sealed partial class KalshiJsonContext : JsonSerializerContext;
