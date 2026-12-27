using System.Text.Json;
using System.Text.Json.Serialization;
using SbPlus.Core.Model;

namespace SbPlus.Core.Serialization;

public static class SystemGraphSerializer
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter(),
            new MetadataDictionaryConverter(),
        },
    }.WithSameNumbers();

    public static string Serialize(SystemGraph graph)
    {
        return JsonSerializer.Serialize(graph, Options);
    }

    public static SystemGraph Deserialize(string json)
    {
        return JsonSerializer.Deserialize<SystemGraph>(json, Options)
            ?? throw new JsonException("Deserialized SystemGraph was null.");
    }
}
