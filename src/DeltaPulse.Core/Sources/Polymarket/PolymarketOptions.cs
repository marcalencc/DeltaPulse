using System.ComponentModel.DataAnnotations;
using DeltaPulse.Core.Sources.Polling;

namespace DeltaPulse.Core.Sources.Polymarket;

public sealed class PolymarketOptions : PollingOptions
{
    /// <summary>Only matches that kick off within this many days are collected.</summary>
    [Range(1, 60)]
    public int DaysAhead { get; set; } = 7;
}
