using System.ComponentModel.DataAnnotations;

namespace DeltaPulse.Collector.Sources.Polling;

public class PollingOptions
{
    /// <summary>Wait between the end of one poll and the start of the next.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "00:04:00")]
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Skips a price when the best buy and sell offers are further apart than this. Exchanges show placeholder
    /// offers, such as 0.94 for all three results, on matches nobody is trading yet.
    /// </summary>
    [Range(0.01, 1)]
    public decimal MaxSpread { get; set; } = 0.10m;

    /// <param name="bid">Null or 0 when nobody is buying.</param>
    public bool IsUsable(decimal? bid, decimal ask) => ask is > 0m and < 1m && ask - (bid ?? 0m) <= MaxSpread;
}
