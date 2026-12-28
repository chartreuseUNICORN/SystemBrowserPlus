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
