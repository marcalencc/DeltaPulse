using System.Text.Json.Serialization;

namespace DeltaPulse.Core.Odds;

[JsonConverter(typeof(JsonStringEnumConverter<MatchOutcome>))]
public enum MatchOutcome
{
    HomeWin,
    Draw,
    AwayWin,
}
