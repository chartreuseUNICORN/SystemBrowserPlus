using System.Text.Json;
using System.Text.Json.Serialization;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Core.Symbols.Editing;

namespace SbPlus.Core.Symbols;

/// <summary>
/// Ties one connector of a family to a connection point of its symbol. The other facts find the
/// connector again when a change to the family gave it a new id.
/// </summary>
/// <param name="Id">Revit <c>Connector.Id</c>, or <see cref="FamilyConnector.UnknownId"/>, which no connector has.</param>
/// <param name="Port">Name of the connection point.</param>
/// <param name="Description">The connector's description in the family, to show to the user.</param>
/// <param name="System">Its system classification, such as "SupplyHydronic".</param>
/// <param name="Origin">Its position in the family, in feet.</param>
/// <param name="Direction">The way it faces in the family.</param>
public sealed record ConnectorLink(
    [property: JsonRequired] int Id, string Port, string? Description = null, string? System = null, Vector3? Origin = null, Vector3? Direction = null);

/// <summary>The symbol of one family, and how its connectors reach it.</summary>
/// <param name="Family">Revit family name.</param>
/// <param name="Symbol">Name of the symbol.</param>
/// <param name="Type">Family type this is for, or null for every type without a link of its own.</param>
public sealed record FamilyLink(string Family, string Symbol, string? Type = null)
{
    public IReadOnlyList<ConnectorLink> Connectors { get; init; } = [];

    /// <summary>
    /// The connection point for the connector at one end of a line, or null when the connector is not
    /// linked or the symbol no longer has that point.
    /// </summary>
    public string? PortFor(EdgeEndpoint? end, string? system, SymbolGlyph glyph) =>
        end is not null && Match(end, system) is { } link
            ? glyph.Ports.Select(p => p.Name).FirstOrDefault(n => link.Port.Equals(n, StringComparison.OrdinalIgnoreCase))
            : null;

    internal bool IsFor(string family, string? type) =>
        Family.Equals(family, StringComparison.OrdinalIgnoreCase) && string.Equals(Type, type, StringComparison.OrdinalIgnoreCase);

    internal ConnectorLink? Match(EdgeEndpoint end, string? system)
    {
        var byId = Connectors.FirstOrDefault(c => c.Id == end.ConnectorId && c.Id != FamilyConnector.UnknownId);
        // Another type of the family can be larger, so a connector may move but not turn.
        if (byId is not null && Faces(byId, end) != false) return byId;

        const double feet = 0.02;
        var there = Connectors.Where(c => Faces(c, end) == true
            && c.Origin is { } a && end.LocalOrigin is { } b && Distance(a, b) < feet).ToList();
        if (there.Count == 1) return there[0];

        var sameSystem = Connectors.Where(c => c.System is not null && c.System.Equals(system, StringComparison.OrdinalIgnoreCase)).ToList();
        return sameSystem.Count == 1 ? sameSystem[0] : byId;
    }

    private static bool? Faces(ConnectorLink link, EdgeEndpoint end) =>
        link.Direction is { } a && end.LocalNormal is { } b ? a.X * b.X + a.Y * b.Y + a.Z * b.Z > 0.9 : null;

    private static double Distance(Vector3 a, Vector3 b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
}

/// <summary>
/// All family links of a symbol folder, kept in one file beside the symbols. Its extension is not
/// <c>.json</c>, so a version of the add-in that does not know it leaves it alone.
/// </summary>
public sealed class FamilyLinks
{
    public const string FileName = "families.links";

    public static FamilyLinks None { get; } = new([]);

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    }.WithSameNumbers();

    private sealed record FileDto(List<FamilyLink>? Families);

    // Read entry by entry, so that a mistake in one leaves the others.
    private sealed record EntriesDto(List<JsonElement>? Families);

    private sealed record EntryDto(string? Family, string? Symbol, string? Type, List<JsonElement>? Connectors);

    public FamilyLinks(IReadOnlyList<FamilyLink> families) => Families = families;

    public IReadOnlyList<FamilyLink> Families { get; }

    /// <summary>The link for a family type: its own, else the one for the whole family.</summary>
    public FamilyLink? Find(string family, string? type)
    {
        var own = Families.Where(l => l.Family.Equals(family, StringComparison.OrdinalIgnoreCase)).ToList();
        return own.FirstOrDefault(l => l.Type is not null && l.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
            ?? own.FirstOrDefault(l => l.Type is null);
    }

    /// <summary>These links with one added, in place of the one for the same family and type.</summary>
    public FamilyLinks With(FamilyLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return new([.. Families.Where(l => !l.IsFor(link.Family, link.Type)), link]);
    }

    /// <summary>Reads a link file that has no mistakes, so that writing it again loses nothing.</summary>
    /// <exception cref="FormatException">The file is valid JSON but an entry has a mistake.</exception>
    /// <exception cref="JsonException">The file is not valid JSON, or is not a list of families.</exception>
    public static FamilyLinks Parse(string json)
    {
        var links = Parse(json, out var skipped);
        return skipped.Count == 0 ? links : throw new FormatException(skipped[0]);
    }

    /// <summary>Reads what it can. Do not write the result back when something was skipped.</summary>
    /// <param name="skipped">What is wrong with each entry or connector that was left out.</param>
    /// <exception cref="JsonException">The file is not valid JSON, or is not a list of families.</exception>
    internal static FamilyLinks Parse(string json, out List<string> skipped)
    {
        skipped = [];
        var families = new List<FamilyLink>();
        var number = 0;
        foreach (var element in JsonSerializer.Deserialize<EntriesDto>(json, Options)?.Families ?? [])
        {
            number++;
            if (Read<EntryDto>(element, $"entry {number}", skipped) is not { } entry) continue;
            if (string.IsNullOrWhiteSpace(entry.Family) || string.IsNullOrWhiteSpace(entry.Symbol))
            {
                skipped.Add($"entry {number} needs \"family\" and \"symbol\"");
                continue;
            }

            var connectors = new List<ConnectorLink>();
            var place = 0;
            foreach (var item in entry.Connectors ?? [])
            {
                var name = $"connector {++place} of \"{entry.Family}\"";
                if (Read<ConnectorLink>(item, name, skipped) is not { } connector) continue;
                if (string.IsNullOrWhiteSpace(connector.Port)) skipped.Add($"{name} needs \"port\"");
                else connectors.Add(connector);
            }

            families.Add(new FamilyLink(entry.Family!, entry.Symbol!, entry.Type) { Connectors = connectors });
        }

        return new(families);
    }

    private static T? Read<T>(JsonElement element, string name, List<string> skipped) where T : class
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            skipped.Add($"{name} must be written as {{ ... }}");
            return null;
        }

        // Checked here because the messages of the serializer name .NET types.
        var known = typeof(T).GetProperties().Select(p => p.Name).ToList();
        List<string> fields;
        try
        {
            fields = element.EnumerateObject().Select(p => p.Name).ToList();
        }
        catch (InvalidOperationException) // Half of a character, such as \ud800.
        {
            skipped.Add($"{name} has a field name that cannot be read");
            return null;
        }

        if (fields.FirstOrDefault(f => !known.Contains(f, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        {
            skipped.Add($"{name} has an unknown field \"{unknown}\"");
            return null;
        }

        if (typeof(T) == typeof(ConnectorLink) && !fields.Contains("id", StringComparer.OrdinalIgnoreCase))
        {
            skipped.Add($"{name} needs \"id\"");
            return null;
        }

        try
        {
            return element.Deserialize<T>(Options);
        }
        catch (JsonException ex)
        {
            skipped.Add($"{name} has a wrong value at \"{ex.Path?.TrimStart('$', '.')}\"");
            return null;
        }
    }

    /// <summary>What is wrong with links that can be read: they name what does not exist, or the same thing twice.</summary>
    internal IEnumerable<string> Mistakes(Func<string, SymbolGlyph?> symbol)
    {
        foreach (var link in Families)
        {
            var name = link.Type is null ? $"\"{link.Family}\"" : $"\"{link.Family}\", type \"{link.Type}\"";
            if (Families.First(l => l.Family.Equals(link.Family, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(l.Type, link.Type, StringComparison.OrdinalIgnoreCase)) != link)
                yield return $"{name} is listed twice; the first entry counts";
            if (link.Connectors.Where(c => c.Id >= 0).GroupBy(c => c.Id).FirstOrDefault(g => g.Count() > 1) is { } twice)
                yield return $"{name} lists connector {twice.Key} twice; the first one counts";
            if (link.Symbol.Equals(nameof(SymbolKind.Plain), StringComparison.OrdinalIgnoreCase))
                continue; // takes the symbol away
            if (symbol(link.Symbol) is not { } glyph)
                yield return $"{name} uses the symbol \"{link.Symbol}\", which does not exist";
            else if (link.Connectors.FirstOrDefault(c => !glyph.Ports.Any(p => c.Port.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) is { } lost)
                yield return $"{name} uses the port \"{lost.Port}\", which \"{link.Symbol}\" does not have";
        }
    }

    public string Write() => JsonSerializer.Serialize(new FileDto([.. Families]), Options);

    /// <summary>The links of a folder; none when it has no link file. Throws like <see cref="Parse(string)"/>.</summary>
    public static FamilyLinks Load(string folder) => ReadFile(folder) is { } json ? Parse(json) : None;

    /// <summary>The links of a folder that can be read.</summary>
    /// <param name="skipped">What is wrong with each entry or connector that was left out.</param>
    internal static FamilyLinks Load(string folder, out List<string> skipped)
    {
        skipped = [];
        return ReadFile(folder) is { } json ? Parse(json, out skipped) : None;
    }

    internal static string? ReadFile(string folder)
    {
        var file = Path.Combine(folder, FileName);
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

    public void Save(string folder) => File.WriteAllText(Path.Combine(folder, FileName), Write());
}
