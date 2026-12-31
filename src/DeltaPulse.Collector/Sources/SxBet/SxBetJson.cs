using System.Text.Json;
using System.Text.Json.Serialization;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.SxBet;

// Only the fields we use.
internal sealed record SxBetReply<T>(T Data);

/// <param name="Markets">Each an <see cref="SxBetMarket"/>, read one by one so that a bad one doesn't cost the others.</param>
/// <param name="NextKey">Missing on the last page.</param>
internal sealed record SxBetMarketPage(JsonElement[] Markets, string? NextKey);

/// <summary>One yes/no question about a match, so home, draw and away are three markets.</summary>
/// <param name="OutcomeOneName">The team this market is about, or "Tie".</param>
/// <param name="TeamOneName">The home team.</param>
/// <param name="GameTime">Kick-off, in seconds since 1970.</param>
/// <param name="LiveEnabled">Whether bets are still taken after kick-off.</param>
internal sealed record SxBetMarket(
    string? MarketHash, string? OutcomeOneName, string? TeamOneName, string? TeamTwoName, long? GameTime,
    [property: JsonPropertyName("sportXeventId")] string? EventId,
    [property: JsonConverter(typeof(OptionalConverter<bool?>))] bool? LiveEnabled,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? LeagueLabel);

/// <param name="BestOdds">Each an <see cref="SxBetOdds"/>, read one by one so that a bad one doesn't cost the others.</param>
internal sealed record SxBetOddsPage(JsonElement[] BestOdds);

/// <param name="OutcomeOne">Null when nobody offers this side.</param>
internal sealed record SxBetOdds(string? MarketHash, SxBetOffer? OutcomeOne, SxBetOffer? OutcomeTwo);

/// <param name="PercentageOdds">The probability times 10^20, as text.</param>
internal sealed record SxBetOffer(string? PercentageOdds);

/// <param name="PeriodTime">Seconds since kick-off without the break, or "-1".</param>
internal sealed record SxBetScore(
    [property: JsonPropertyName("sportXeventId")]
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? EventId,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? CurrentPeriod,
    [property: JsonConverter(typeof(OptionalConverter<string>))] string? PeriodTime,
    [property: JsonConverter(typeof(OptionalConverter<int?>))] int? TeamOneScore,
    [property: JsonConverter(typeof(OptionalConverter<int?>))] int? TeamTwoScore);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SxBetReply<SxBetMarketPage>), TypeInfoPropertyName = "Markets")]
[JsonSerializable(typeof(SxBetReply<SxBetOddsPage>), TypeInfoPropertyName = "Odds")]
[JsonSerializable(typeof(SxBetReply<SxBetScore[]>), TypeInfoPropertyName = "Scores")]
[JsonSerializable(typeof(SxBetMarket))]
[JsonSerializable(typeof(SxBetOdds))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(bool?))]
internal sealed partial class SxBetJsonContext : JsonSerializerContext;
