using System.Text.Json;
using System.Text.Json.Nodes;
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

    public static UserSettings Deserialize(string json) => Deserialize(json, out _);

    /// <summary>
    /// Reads settings that may have been edited by hand. A value that cannot be read is left out, so that it
    /// gets its default and everything else is kept.
    /// </summary>
    /// <param name="problems">One line for each value left out.</param>
    /// <exception cref="JsonException">The text is not a JSON object, so nothing in it can be read.</exception>
    public static UserSettings Deserialize(string json, out IReadOnlyList<string> problems)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("The settings are not a JSON object.");

        var root = Copy(document.RootElement)!;
        var found = new List<string>();
        problems = found;
        while (true)
        {
            try
            {
                return root.Deserialize<UserSettings>(Options)!;
            }
            catch (JsonException ex)
            {
                // Each round takes something out, so this ends.
                if (Remove(root, ex.Path) is not { } removed) throw;
                found.Add($"{removed} cannot be read, so its default is used");
            }
        }
    }

    /// <summary>A name that occurs twice keeps its last value, as when reading the text directly. An empty place
    /// in a list is left out.</summary>
    private static JsonNode? Copy(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var property in element.EnumerateObject())
                    obj[property.Name] = Copy(property.Value);
                return obj;
            case JsonValueKind.Array:
                return new JsonArray(element.EnumerateArray().Select(Copy).Where(n => n is not null).ToArray());
            default:
                return JsonValue.Create(element.Clone());
        }
    }

    /// <summary>
    /// Takes out what an error path such as <c>$.disciplines.Piping.componentRules[0].runIn</c> leads to, or as
    /// much of it as exists. Returns its place, or null when the path leads nowhere.
    /// </summary>
    private static string? Remove(JsonNode root, string? path)
    {
        if (path is not { Length: > 0 }) return null;
        var end = 1; // after the $
        Action? remove = null;
        for (var node = root; node is not null && Step(node, path, ref end) is { } step; node = step.Child)
            remove = step.Remove;

        remove?.Invoke();
        return remove is null ? null : path.Substring(1, end - 1).TrimStart('.');
    }

    // Matches the names that are there instead of parsing the path, whose quoting differs between versions.
    private static (JsonNode? Child, Action Remove)? Step(JsonNode node, string path, ref int end)
    {
        IEnumerable<(string Text, JsonNode? Child, Action Remove)> steps = node switch
        {
            JsonObject obj => obj.SelectMany(p => new[] { "." + p.Key, $"['{p.Key}']" }
                .Select(text => (text, p.Value, new Action(() => obj.Remove(p.Key))))),
            JsonArray array => array.Select((child, i) => ($"[{i}]", child, new Action(() => array.RemoveAt(i)))),
            _ => [],
        };
        foreach (var (text, child, remove) in steps)
        {
            var after = end + text.Length;
            if (string.CompareOrdinal(path, end, text, 0, text.Length) != 0) continue;
            if (path.Length > after && path[after] is not ('.' or '[')) continue;
            end = after;
            return (child, remove);
        }

        return null;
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
