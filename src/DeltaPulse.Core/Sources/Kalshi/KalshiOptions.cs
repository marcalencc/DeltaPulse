using System.ComponentModel.DataAnnotations;
using DeltaPulse.Core.Sources.Polling;

namespace DeltaPulse.Core.Sources.Kalshi;

public sealed class KalshiOptions : PollingOptions
{
    /// <summary>
    /// Kalshi's ids for the competitions to collect, such as "KXEPLGAME". Each one is a separate request, and
    /// Kalshi has about 180 of them for soccer, so list only the ones you want.
    /// </summary>
    [Required, MinLength(1)]
    public string[] Series { get; set; } = [];
}
