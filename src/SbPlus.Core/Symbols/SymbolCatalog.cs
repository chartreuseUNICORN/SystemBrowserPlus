using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols;

/// <summary>
/// Every symbol that can be drawn, by name: the built-in <see cref="SymbolKind"/>s plus the
/// user's symbol files. A file named after a built-in symbol replaces it everywhere.
/// </summary>
public sealed class SymbolCatalog
{
    private readonly Dictionary<string, SymbolGlyph?> _glyphs = new(StringComparer.OrdinalIgnoreCase);

    public static SymbolCatalog BuiltIn { get; } = new(new Dictionary<string, SymbolGlyph>(), [], FamilyLinks.None);

    private SymbolCatalog(IReadOnlyDictionary<string, SymbolGlyph> custom, IReadOnlyList<string> problems, FamilyLinks links)
    {
        foreach (var kind in Enum.GetValues<SymbolKind>())
            _glyphs[kind.ToString()] = SymbolLibrary.Get(kind);
        foreach (var (name, glyph) in custom)
            _glyphs[name] = glyph;
        CustomNames = custom.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        Problems = problems;
        Links = links;
    }

    /// <summary>Which families use which symbol and how their connectors reach it.</summary>
    public FamilyLinks Links { get; }

    /// <summary>Names of the symbols that came from files.</summary>
    public IReadOnlyList<string> CustomNames { get; }

    /// <summary>One line per file that could not be used, naming the file and the mistake.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>All names, the user's own first.</summary>
    public IReadOnlyList<string> Names =>
        [.. CustomNames, .. Enum.GetNames<SymbolKind>().Where(n => !CustomNames.Contains(n, StringComparer.OrdinalIgnoreCase))];

    public bool Contains(string name) => _glyphs.ContainsKey(name);

    /// <summary>The glyph, or null for a plain node or an unknown name.</summary>
    public SymbolGlyph? Get(string name) => _glyphs.GetValueOrDefault(name);

    /// <summary>
    /// This catalog with the symbols that the families of a system carry. They go before the links and symbols of the
    /// user. Each gets a name that shows its family, so that it never replaces a symbol of the same name.
    /// </summary>
    public SymbolCatalog WithEmbedded(SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var types = graph.Nodes
            .Select(n => (Family: Text(n, SymbolResolver.FamilyKey), Type: Text(n, SymbolResolver.FamilyTypeKey), Symbol: Text(n, SymbolResolver.EmbeddedSymbolKey)))
            .Where(t => t.Family is not null && t.Symbol is not null)
            .GroupBy(t => (t.Family!.ToUpperInvariant(), t.Type?.ToUpperInvariant())).Select(g => g.First());
        return WithEmbedded(types.Select(t => (t.Family!, t.Type, t.Symbol)), out _);

        static string? Text(SysNode node, string key) => node.Metadata.GetValueOrDefault(key) as string;
    }

    /// <param name="types">Family types with the text each one carries.</param>
    /// <param name="name">Name of the last of these symbols in the new catalog, or null when none could be used.</param>
    public SymbolCatalog WithEmbedded(IEnumerable<(string Family, string? Type, string? Text)> types, out string? name)
    {
        ArgumentNullException.ThrowIfNull(types);
        name = null;
        var custom = CustomNames.ToDictionary(n => n, n => _glyphs[n]!, StringComparer.OrdinalIgnoreCase);
        var problems = Problems.ToList();
        var links = Links;
        var known = new Dictionary<(string, string), (EmbeddedSymbolCheck Check, string Name)>();
        foreach (var (family, type, text) in types)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            // Mostly all types of a family carry the same symbol.
            if (!known.TryGetValue((family, text!), out var found))
            {
                var check = EmbeddedSymbolChecker.Check(text);
                var free = "";
                if (check.Symbol is { } symbol)
                {
                    for (var i = 1; free.Length == 0 || custom.ContainsKey(free) || Contains(free); i++)
                        free = $"{symbol.Name} (in {family}{(i == 1 ? "" : $", {i}")})";
                    custom[free] = symbol.Glyph;
                }

                known[(family, text!)] = found = (check, free);
                problems.AddRange(check.Problems.Select(p => $"Symbol in the family {family}: {p}"));
            }

            if (found.Check.Symbol is not { } usable) continue;
            name = found.Name;
            links = links.With(usable.LinkFor(family, type) with { Symbol = name });
        }

        return known.Count == 0 ? this : new SymbolCatalog(custom, problems, links);
    }

    /// <summary>
    /// The text that gives a family type the symbol it has in this catalog, with its links, or null when no link gives it one.
    /// </summary>
    /// <param name="folder">The folder this catalog was read from.</param>
    /// <exception cref="FormatException">A family cannot carry this symbol; the message says why.</exception>
    public string? EmbeddedTextFor(string folder, string family, string? type)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (Links.Find(family, type) is not { } link || Get(link.Symbol) is not { } glyph) return null;

        var file = Path.Combine(folder, link.Symbol + ".json");
        var text = EmbeddedSymbol.Write(link.Symbol, File.Exists(file) ? File.ReadAllText(file) : SymbolFile.Write(glyph), link.Connectors);
        var check = EmbeddedSymbolChecker.Check(text);
        return check.State == EmbeddedSymbolState.Usable
            ? text
            : throw new FormatException($"{link.Symbol} cannot go into a family: {string.Join("; ", check.Problems)}");
    }

    /// <summary>
    /// Reads every <c>*.json</c> in a folder. The symbol's name is the file name. A file with a
    /// mistake is skipped and reported in <see cref="Problems"/>; it never stops the others.
    /// </summary>
    public static SymbolCatalog Load(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var custom = new Dictionary<string, SymbolGlyph>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        string[] files;
        try
        {
            files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : [];
        }
        catch (Exception ex) // This runs when Revit starts, so nothing in the folder may stop it.
        {
            return new SymbolCatalog(custom, [$"{folder}: {ex.Message}"], FamilyLinks.None);
        }

        foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            try
            {
                if (name.Equals(nameof(SymbolKind.Plain), StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("the name Plain is reserved for components without a symbol");
                custom[name] = SymbolFile.Parse(File.ReadAllText(file), folder);
            }
            catch (Exception ex)
            {
                problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        var links = FamilyLinks.None;
        try
        {
            if (Directory.Exists(folder))
            {
                links = FamilyLinks.Load(folder, out var skipped);
                problems.AddRange(skipped.Select(s => $"{FamilyLinks.FileName}: {s}"));
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{FamilyLinks.FileName}: {ex.Message}");
        }

        problems.AddRange(links.Mistakes(name => custom.TryGetValue(name, out var own) ? own : BuiltIn.Get(name))
            .Select(m => $"{FamilyLinks.FileName}: {m}"));
        return new SymbolCatalog(custom, problems, links);
    }
}
