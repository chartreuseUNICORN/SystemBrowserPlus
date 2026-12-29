using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>
/// The symbol a family carries inside itself, as text in a hidden parameter of its types: a symbol file without
/// pictures and the links between the family's connectors and its ports. Read it with <see cref="EmbeddedSymbolChecker"/>.
/// Design: <c>docs/design/family-symbols.md</c>.
/// </summary>
public sealed record EmbeddedSymbol(string Name, SymbolGlyph Glyph, IReadOnlyList<ConnectorLink> Connectors)
{
    /// <summary>The version this add-in writes. Raise it when an older add-in would misread the text.</summary>
    public const int Version = 1;

    /// <summary>Line art takes a few thousand characters. How many a Revit parameter holds is still to be tested.</summary>
    public const int MaxLength = 256_000;

    internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    }.WithSameNumbers();

    internal sealed record Dto(int Version, string? Name, JsonElement Symbol, List<JsonElement>? Connectors);

    /// <summary>
    /// The text to put into a family. The symbol file goes in as it is written, so nothing in it is lost. Check the
    /// result before storing it: a symbol with a picture, for one, cannot be embedded.
    /// </summary>
    /// <param name="symbolFile">Contents of the symbol file.</param>
    /// <exception cref="JsonException">The symbol file is not valid JSON.</exception>
    public static string Write(string name, string symbolFile, IReadOnlyList<ConnectorLink> connectors)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(symbolFile);
        ArgumentNullException.ThrowIfNull(connectors);

        var symbol = JsonSerializer.Deserialize<JsonElement>(symbolFile, Options);
        return JsonSerializer.Serialize(
            new Dto(Version, name, symbol, connectors.Select(c => JsonSerializer.SerializeToElement(c, Options)).ToList()), Options);
    }

    /// <summary>Whether two texts say the same, whatever their spacing and the order of their fields.</summary>
    public static bool Same(string first, string second)
    {
        try
        {
            return JsonNode.DeepEquals(Node(first), Node(second));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) // ArgumentException: a field is there twice.
        {
            return first == second;
        }

        static JsonNode? Node(string text) => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        });
    }

    /// <summary>These links as those of one family type, the way the layout uses them.</summary>
    public FamilyLink LinkFor(string family, string? type) => new(family, Name, type) { Connectors = Connectors };
}
