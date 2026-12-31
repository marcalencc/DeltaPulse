using System.Threading.Channels;
using Microsoft.Extensions.Options;
using DeltaPulse.Core.Odds;

namespace DeltaPulse.Collector.Pipeline;

/// <summary>Sits between sources and workers. Never blocks a source: when full, the oldest price goes.</summary>
public sealed class SnapshotQueue
{
    private readonly Channel<EventSnapshot> _channel;
    private readonly PipelineMetrics _metrics;

    public SnapshotQueue(IOptions<PipelineOptions> options, PipelineMetrics metrics)
    {
        _metrics = metrics;
        _channel = Channel.CreateBounded<EventSnapshot>(
            new BoundedChannelOptions(options.Value.QueueCapacity) { FullMode = BoundedChannelFullMode.DropOldest },
            _ => metrics.CountDropped());
    }

    public int Count => _channel.Reader.Count;

    public void Enqueue(EventSnapshot snapshot)
    {
        _metrics.CountReceived();
        _channel.Writer.TryWrite(snapshot);
    }

    public IAsyncEnumerable<EventSnapshot> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
