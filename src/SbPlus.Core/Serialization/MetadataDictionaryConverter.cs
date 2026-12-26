using System.Text.Json;
using System.Text.Json.Serialization;

namespace SbPlus.Core.Serialization;

/// <summary>
/// Handles the heterogeneous <c>Metadata</c> bag (<see cref="IReadOnlyDictionary{TKey,TValue}"/>
/// of <c>string</c> to <c>object?</c>), writing values as their natural JSON types and reading
/// them back as string, double, bool, or null.
/// </summary>
public sealed class MetadataDictionaryConverter : JsonConverter<IReadOnlyDictionary<string, object?>>
{
    public override IReadOnlyDictionary<string, object?> Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected StartObject token for metadata, got {reader.TokenType}.");
        }

        var result = new Dictionary<string, object?>();

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected PropertyName token in metadata, got {reader.TokenType}.");
            }

            var key = reader.GetString()!;
            reader.Read();

            object? value = reader.TokenType switch
            {
                JsonTokenType.Null => null,
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.True => true,
                JsonTokenType.False => false,
                JsonTokenType.Number => NumberText.ReadDouble(ref reader),
                _ => throw new JsonException($"Unsupported metadata value token: {reader.TokenType}."),
            };

            result[key] = value;
        }

        throw new JsonException("Unexpected end of JSON while reading metadata object.");
    }

    public override void Write(
        Utf8JsonWriter writer, IReadOnlyDictionary<string, object?> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        foreach (var (key, val) in value)
        {
            writer.WritePropertyName(key);

            switch (val)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case string s:
                    writer.WriteStringValue(s);
                    break;
                case bool b:
                    writer.WriteBooleanValue(b);
                    break;
                case double d:
                    NumberText.WriteNumber(writer, d);
                    break;
                case float f:
                    NumberText.WriteNumber(writer, f);
                    break;
                case int i:
                    writer.WriteNumberValue(i);
                    break;
                case long l:
                    writer.WriteNumberValue(l);
                    break;
                default:
                    JsonSerializer.Serialize(writer, val, val.GetType(), options);
                    break;
            }
        }

        writer.WriteEndObject();
    }
}
