using System.ComponentModel.DataAnnotations;

namespace DeltaPulse.Collector.Sources.Mock;

public sealed class MockOddsOptions
{
    [Range(1, 2000)]
    public int TicksPerSecond { get; set; } = 500;

    /// <summary>The same seed always produces the same sequence of prices.</summary>
    public int Seed { get; set; } = 42;
}
