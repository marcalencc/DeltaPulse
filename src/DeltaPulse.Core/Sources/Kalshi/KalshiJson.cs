using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.Core.Sources.Kalshi;

// Only the fields we use.
internal sealed record KalshiPage(KalshiEvent[] Events, string? Cursor);

/// <param name="Title">"Home vs Away".</param>
internal sealed record KalshiEvent(string EventTicker, string Title, KalshiMarket[]? Markets);

/// <param name="YesSubTitle">The team this Yes/No market is about, or "Tie".</param>
/// <param name="YesBidDollars">Highest price someone will pay for Yes. 0 when there are no buyers.</param>
/// <param name="YesAskDollars">Cheapest price at which Yes can be bought, from 0 to 1. Sent as text.</param>
internal sealed record KalshiMarket(string YesSubTitle, string Status, decimal? YesBidDollars, decimal? YesAskDollars);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(KalshiPage))]
internal sealed partial class KalshiJsonContext : JsonSerializerContext;
