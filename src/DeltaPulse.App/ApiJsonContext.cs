using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.App;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(LiveEventsResponse))]
[JsonSerializable(typeof(SourcesResponse))]
internal sealed partial class ApiJsonContext : JsonSerializerContext;
