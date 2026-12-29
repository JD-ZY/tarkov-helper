using System.Text.Json;
using System.Text.Json.Serialization;

namespace TarkovHelper.Core.JsonFallback;

// Reads a missing number or yes/no as 0 or no. Without this, one PvE quest
// with "experience": null (December 2026) kept every PvE quest from loading.
internal sealed class BlankNumberConverter<T> : JsonConverter<T> where T : struct
{
    public override bool HandleNull => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? default : JsonSerializer.Deserialize<T>(ref reader);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value);
}
