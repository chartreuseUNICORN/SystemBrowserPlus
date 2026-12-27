using System.Text.Json;
using System.Text.Json.Serialization;
using SbPlus.Core.Layout;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Settings;

public static class SettingsSerializer
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(),
            new SymbolColorConverter(),
        },
    }.WithSameNumbers();

    public static string Serialize(UserSettings settings)
    {
        return JsonSerializer.Serialize(settings, Options);
    }

    public static UserSettings Deserialize(string json)
    {
        return JsonSerializer.Deserialize<UserSettings>(json, Options)
            ?? throw new JsonException("Deserialized UserSettings was null.");
    }
}

/// <summary>
/// Serializes <see cref="SymbolColor"/> as a JSON object with r, g, b, a fields
/// since it is a readonly record struct with constructor parameters that STJ
/// cannot deserialize via the default reflection-based converter.
/// </summary>
public sealed class SymbolColorConverter : JsonConverter<SymbolColor>
{
    public override SymbolColor Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected StartObject token for SymbolColor, got {reader.TokenType}.");
        }

        byte r = 0, g = 0, b = 0, a = 255;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new SymbolColor(r, g, b, a);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected PropertyName token in SymbolColor, got {reader.TokenType}.");
            }

            var propertyName = reader.GetString();
            reader.Read();

            switch (propertyName)
            {
                case "r":
                    r = reader.GetByte();
                    break;
                case "g":
                    g = reader.GetByte();
                    break;
                case "b":
                    b = reader.GetByte();
                    break;
                case "a":
                    a = reader.GetByte();
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        throw new JsonException("Unexpected end of JSON while reading SymbolColor object.");
    }

    public override void Write(Utf8JsonWriter writer, SymbolColor value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("r", value.R);
        writer.WriteNumber("g", value.G);
        writer.WriteNumber("b", value.B);
        writer.WriteNumber("a", value.A);
        writer.WriteEndObject();
    }
}
