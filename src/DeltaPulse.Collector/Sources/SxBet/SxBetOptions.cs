using System.ComponentModel.DataAnnotations;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.SxBet;

public sealed class SxBetOptions : PollingOptions
{
    /// <summary>Secret: keep it in user secrets or an environment variable, never in a file that gets committed.</summary>
    [Required(ErrorMessage = "SX Bet is on, but Sources:SxBet:ApiKey is not set.")]
    public string ApiKey { get; set; } = "";
}
