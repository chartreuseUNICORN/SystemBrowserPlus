using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Layout;

/// <summary>
/// Which fittings stay on a drawing that folds pipe, duct and fittings into its lines: those the user gave a
/// symbol, and those on the list in <see cref="DisciplineSettings.ShownFittings"/>. Every other fitting with two
/// connections is part of its line, whatever is known about it. A fitting that joins more lines is a junction,
/// which can't be folded.
/// </summary>
public static class ShownFittings
{
    /// <summary><see cref="SysNode.Metadata"/> key: see <see cref="IsShown"/>.</summary>
    internal const string Key = "ShownFitting";

    private static readonly IReadOnlyList<string> Piping =
        [nameof(SymbolKind.Trap), nameof(SymbolKind.Cleanout), nameof(SymbolKind.Union)];

    /// <summary>The list for a discipline whose settings have none. Duct unions only join two lengths of duct.</summary>
    public static IReadOnlyList<string> DefaultFor(Discipline discipline) => discipline == Discipline.Duct ? [] : Piping;

    /// <summary>Whether a fitting stays visible. Known once <see cref="Mark"/> has run.</summary>
    public static bool IsShown(SysNode node) => node.Metadata.GetValueOrDefault(Key) is true;

    /// <summary>
    /// The graph with every fitting marked that stays visible under these settings. The mark is on the graph so
    /// that the drawing and whatever looks up its lines agree on where a line ends.
    /// </summary>
    public static SystemGraph Mark(SystemGraph graph, DisciplineSettings settings, SymbolCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(settings);
        var listed = settings.ShownFittings ?? DefaultFor(graph.Discipline);
        var changed = false;
        var nodes = graph.Nodes.Select(MarkNode).ToList();
        return changed ? graph with { Nodes = nodes } : graph;

        SysNode MarkNode(SysNode node)
        {
            var isShown = node.Kind == NodeKind.InlineComponent
                && (listed.Any(entry => Matches(entry, node)) || SymbolResolver.HasUserSymbol(node, settings, catalog));
            if (isShown == IsShown(node)) return node;
            changed = true;
            var metadata = node.Metadata.Where(m => m.Key != Key).ToDictionary(m => m.Key, m => m.Value);
            if (isShown) metadata[Key] = true;
            return node with { Metadata = metadata };
        }
    }

    /// <summary>
    /// An entry is a Revit part type or a part of the family or type name. Three words stand for what Revit
    /// has no part type for: traps and cleanouts are elbows, tees or caps to it, and it calls a coupling a union.
    /// </summary>
    internal static bool Matches(string entry, SysNode node)
    {
        entry = entry.Trim();
        if (entry.Length == 0) return false;
        if (Piping.Contains(entry, StringComparer.OrdinalIgnoreCase))
            return SymbolResolver.FittingKind(node).ToString().Equals(entry, StringComparison.OrdinalIgnoreCase);
        return entry.Equals(node.Metadata.GetValueOrDefault(SymbolResolver.PartTypeKey) as string, StringComparison.OrdinalIgnoreCase)
            || $"{node.Metadata.GetValueOrDefault(SymbolResolver.FamilyKey)} {node.Name}".Contains(entry, StringComparison.OrdinalIgnoreCase);
    }
}
