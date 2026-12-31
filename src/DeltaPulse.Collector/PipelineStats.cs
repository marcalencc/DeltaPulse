using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.Collector;

/// <summary>Counts since the collector started.</summary>
public sealed record PipelineStats(
    long Received, long Changed, long Ignored, long Dropped, long Failed, int Queued);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PipelineStats))]
internal sealed partial class CollectorJsonContext : JsonSerializerContext;
