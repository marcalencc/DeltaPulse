using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.Core.Sources.Polymarket;

// Only the fields we use.
internal sealed record PolymarketPage(PolymarketMarket[] Markets, [property: JsonPropertyName("next_cursor")] string? NextCursor);

/// <param name="GroupItemTitle">The team this Yes/No market is about, or "Draw (A vs. B)".</param>
/// <param name="BestBid">Highest price someone will pay for Yes. Missing when there are no buyers.</param>
/// <param name="BestAsk">Cheapest price at which Yes can be bought, from 0 to 1.</param>
internal sealed record PolymarketMarket(
    string? GroupItemTitle, decimal? BestBid, decimal? BestAsk, bool AcceptingOrders, PolymarketEvent[]? Events);

/// <param name="Title">"Home vs. Away".</param>
internal sealed record PolymarketEvent(string Id, string Title, bool? Ended);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PolymarketPage))]
internal sealed partial class PolymarketJsonContext : JsonSerializerContext;
