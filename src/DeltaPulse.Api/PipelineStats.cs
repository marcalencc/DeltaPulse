using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.Api;

/// <summary>Counts since this copy of the app started.</summary>
public sealed record PipelineStats(
    long Received, long Changed, long Ignored, long Dropped, long Failed, int Queued);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PipelineStats))]
[JsonSerializable(typeof(LiveEventsResponse))]
[JsonSerializable(typeof(SourcesResponse))]
internal sealed partial class ApiJsonContext : JsonSerializerContext;
