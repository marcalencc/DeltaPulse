using System.Text.Json;
using System.Text.Json.Serialization;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.Polymarket;

// Only the fields we use.
internal sealed record PolymarketPage(PolymarketMarket[] Markets, [property: JsonPropertyName("next_cursor")] string? NextCursor);

/// <param name="GroupItemTitle">The team this Yes/No market is about, or "Draw (A vs. B)".</param>
/// <param name="BestBid">Highest price someone will pay for Yes. Missing when there are no buyers.</param>
/// <param name="BestAsk">Cheapest price at which Yes can be bought, from 0 to 1.</param>
internal sealed record PolymarketMarket(
    string? GroupItemTitle, decimal? BestBid, decimal? BestAsk, bool AcceptingOrders, PolymarketEvent[]? Events);

/// <param name="Title">"Home vs. Away".</param>
/// <param name="StartTime">Kick-off. Text, because a time without a zone would be read as this computer's local time.</param>
/// <param name="Score">"1-2", home first. Missing before kick-off, and for leagues without live scores.</param>
/// <param name="Elapsed">Minutes played, such as "70".</param>
/// <param name="Period">"1H", "HT", "2H", "FT", "VFT" and so on.</param>
internal sealed record PolymarketEvent(
    string Id, string Title, bool? Ended,
    [property: JsonConverter(typeof(OptionalConverter<bool?>))] bool? Live,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? StartTime,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? Score,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? Elapsed,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? Period,
    [property: JsonConverter(typeof(OptionalConverter<PolymarketSeries[]>))] PolymarketSeries[]? Series);

/// <param name="Title">The league, sometimes with the season, such as "La Liga 2025".</param>
internal sealed record PolymarketSeries(string? Title);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PolymarketPage))]
[JsonSerializable(typeof(PolymarketSeries[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool?))]
internal sealed partial class PolymarketJsonContext : JsonSerializerContext;
