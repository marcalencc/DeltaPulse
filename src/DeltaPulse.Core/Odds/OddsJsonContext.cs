using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeltaPulse.Core.Odds;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(EventSnapshot))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<EventSnapshot>))]
public sealed partial class OddsJsonContext : JsonSerializerContext;
