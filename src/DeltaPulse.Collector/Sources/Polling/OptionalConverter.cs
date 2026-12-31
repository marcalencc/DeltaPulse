using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DeltaPulse.Collector.Sources.Polling;

/// <summary>
/// For details that are nice to have, such as a score. A value in an unexpected format is read as missing, where it
/// would otherwise fail the whole reply and lose its prices. The type must be registered in the JSON context.
/// </summary>
internal sealed class OptionalConverter<T> : JsonConverter<T?>
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        try
        {
            return value.Deserialize((JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options) =>
        throw new NotSupportedException("Replies from bookmakers are only read.");
}
