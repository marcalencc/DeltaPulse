using System.ComponentModel.DataAnnotations;

namespace DeltaPulse.Collector.Pipeline;

public sealed class PipelineOptions
{
    /// <summary>When the queue is full, the oldest waiting price is dropped.</summary>
    [Range(1, 1_000_000)]
    public int QueueCapacity { get; set; } = 10_000;

    [Range(1, 64)]
    public int Workers { get; set; } = 4;

    /// <summary>Wait before restarting a failed source. Doubles with each failure in a row, up to a minute.</summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "00:01:00")]
    public TimeSpan SourceRestartDelay { get; set; } = TimeSpan.FromSeconds(1);
}
