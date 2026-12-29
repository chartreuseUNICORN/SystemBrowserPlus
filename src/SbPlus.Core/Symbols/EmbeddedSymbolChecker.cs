using System.Globalization;
using System.Text.Json;
using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols;

public enum EmbeddedSymbolState
{
    /// <summary>The family carries no symbol.</summary>
    None,

    /// <summary>There is a symbol to draw. <see cref="EmbeddedSymbolCheck.Problems"/> can still name links that were left out.</summary>
    Usable,

    /// <summary>Not to be drawn.</summary>
    Broken,

    /// <summary>Written by a newer add-in. Not to be drawn, and not to be overwritten.</summary>
    TooNew,
}

/// <param name="Symbol">Set only when the state is <see cref="EmbeddedSymbolState.Usable"/>.</param>
/// <param name="Problems">What was left out and why, to show to the user.</param>
public sealed record EmbeddedSymbolCheck(EmbeddedSymbolState State, EmbeddedSymbol? Symbol, IReadOnlyList<string> Problems);

/// <summary>
/// Reads the symbol text of a family. A family can come from anyone and other tools can change its parameters, so
/// nothing in the text is trusted, and no text makes this throw.
/// </summary>
public static class EmbeddedSymbolChecker
{
    /// <summary>In drawing units, far outside any symbol. Bigger numbers would break the drawing.</summary>
    private const double MaxPosition = 100_000;

    /// <param name="text">Value of the parameter; null or blank when the family has none.</param>
    /// <param name="connectors">
    /// The connectors the family has now, with their system classification, to report links that lost theirs.
    /// Null when they are not known.
    /// </param>
    public static EmbeddedSymbolCheck Check(string? text, IReadOnlyList<(EdgeEndpoint End, string? System)>? connectors = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(EmbeddedSymbolState.None, null, []);
        if (text!.Length > EmbeddedSymbol.MaxLength)
            return Broken($"the symbol is too large: {text.Length} characters, and {EmbeddedSymbol.MaxLength} is the most");

        try
        {
            // The version comes first: a newer format may have fields that are unknown here.
            if (VersionOf(text) is not { } version) return Broken("the text has no version");
            if (version > EmbeddedSymbol.Version)
                return new(EmbeddedSymbolState.TooNew, null, ["the symbol was made with a newer version of SystemBrowser+; update the add-in to see it"]);
            if (version < 1) return Broken($"version {version} does not exist");

            var data = JsonSerializer.Deserialize<EmbeddedSymbol.Dto>(text, EmbeddedSymbol.Options)!;
            if (string.IsNullOrWhiteSpace(data.Name)) return Broken("the symbol has no name");
            if (data.Symbol.ValueKind != JsonValueKind.Object) return Broken("the text has no symbol");
            if (HasPictures(data.Symbol))
                return Broken("the symbol has a picture, and a family can only carry lines, arcs and fills");

            var glyph = SymbolFile.Parse(data.Symbol.GetRawText(), "");
            if (!IsNearby(glyph)) return Broken("the symbol has a point that is much too far away");

            var problems = new List<string>();
            var links = Links(data.Connectors ?? [], glyph, problems);
            var symbol = new EmbeddedSymbol(data.Name!, glyph, links);
            if (connectors is not null) problems.AddRange(Lost(symbol, connectors));
            return new(EmbeddedSymbolState.Usable, symbol, problems);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return Broken(ex.Message);
        }
    }

    private static EmbeddedSymbolCheck Broken(string problem) => new(EmbeddedSymbolState.Broken, null, [problem]);

    private static int? VersionOf(string text)
    {
        var root = JsonSerializer.Deserialize<JsonElement>(text, EmbeddedSymbol.Options);
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var field in root.EnumerateObject())
        {
            if (field.Name.Equals("version", StringComparison.OrdinalIgnoreCase))
                return field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out var version) ? version : null;
        }

        return null;
    }

    /// <summary>Asked before parsing, because the parser would look for the picture on disk.</summary>
    private static bool HasPictures(JsonElement symbol) => symbol.EnumerateObject().Any(field =>
        field.Name.Equals("images", StringComparison.OrdinalIgnoreCase)
        && field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() > 0);

    private static bool IsNearby(SymbolGlyph glyph) =>
        glyph.Paths.Select(p => p.Data).Append(glyph.Outline ?? "")
            .SelectMany(data => data.Split(' '))
            .All(token => !double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || Near(number))
        && glyph.Texts.All(t => Near(t.X) && Near(t.Y) && Near(t.Size))
        && glyph.Anchors.Values.All(a => Near(a.X) && Near(a.Y));

    private static bool Near(double number) => Math.Abs(number) <= MaxPosition;

    /// <summary>The links that can be used. A mistake in one leaves the others.</summary>
    private static List<ConnectorLink> Links(List<JsonElement> entries, SymbolGlyph glyph, List<string> problems)
    {
        var links = new List<ConnectorLink>();
        for (var i = 0; i < entries.Count; i++)
        {
            ConnectorLink? link;
            try
            {
                link = entries[i].Deserialize<ConnectorLink>(EmbeddedSymbol.Options);
            }
            catch (JsonException ex)
            {
                problems.Add($"connector link {i + 1}: {ex.Message}");
                continue;
            }

            if (link is null || string.IsNullOrWhiteSpace(link.Port))
                problems.Add($"connector link {i + 1} names no port");
            else if (!glyph.Ports.Any(p => link.Port.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
                problems.Add($"connector {link.Id} is linked to the port \"{link.Port}\", which the symbol does not have");
            // A negative id stands for a connector whose id was not known, so there can be several.
            else if (link.Id >= 0 && links.Any(l => l.Id == link.Id))
                problems.Add($"connector {link.Id} is linked twice; the first link counts");
            else
                links.Add(link);
        }

        return links;
    }

    /// <summary>The links that no connector of the family uses any more.</summary>
    private static IEnumerable<string> Lost(EmbeddedSymbol symbol, IReadOnlyList<(EdgeEndpoint End, string? System)> connectors)
    {
        foreach (var link in symbol.Connectors)
        {
            // Asked of each link alone, with the rules the layout uses to find a connector again.
            var alone = new FamilyLink("", symbol.Name) { Connectors = [link] };
            if (!connectors.Any(c => alone.PortFor(c.End, c.System, symbol.Glyph) is not null))
                yield return $"no connector of the family matches the link to the port \"{link.Port}\"";
        }
    }
}
