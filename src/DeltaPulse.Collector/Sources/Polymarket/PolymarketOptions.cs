using System.ComponentModel.DataAnnotations;
using DeltaPulse.Collector.Sources.Polling;

namespace DeltaPulse.Collector.Sources.Polymarket;

public sealed class PolymarketOptions : PollingOptions
{
    /// <summary>Only matches that kick off within this many days are collected.</summary>
    [Range(1, 60)]
    public int DaysAhead { get; set; } = 7;
}
