namespace DeltaPulse.Collector.Pipeline;

/// <summary>Counts for this process since it started.</summary>
public sealed class PipelineMetrics
{
    private long _received, _dropped, _changed, _ignored, _failed;

    public long Received => Interlocked.Read(ref _received);
    public long Dropped => Interlocked.Read(ref _dropped);
    public long Changed => Interlocked.Read(ref _changed);
    public long Ignored => Interlocked.Read(ref _ignored);
    public long Failed => Interlocked.Read(ref _failed);

    public void CountReceived() => Interlocked.Increment(ref _received);
    public void CountDropped() => Interlocked.Increment(ref _dropped);
    public void CountChanged() => Interlocked.Increment(ref _changed);
    public void CountIgnored() => Interlocked.Increment(ref _ignored);
    public void CountFailed() => Interlocked.Increment(ref _failed);
}
