using System.Text;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Revit.App;

/// <summary>
/// The "=== LEVELS ===" block of the extraction diagnostics: the document's level grid, and how
/// confidently each node was placed on it. The per-source histogram is the point of the block —
/// a graph whose nodes are mostly <c>Geometry</c>-sourced is one where the model does not carry
/// levels and a riser layout is guessing. Shared by the piping and duct commands so both report
/// it identically.
/// </summary>
internal static class GraphLevelSummary
{
    public static void Append(StringBuilder sb, SystemGraph graph)
    {
        sb.AppendLine("=== LEVELS ===");
        try
        {
            sb.AppendLine($"Document levels: {graph.Levels.Count}");
            foreach (var level in graph.Levels)
                sb.AppendLine($"  {level.Name} @ {level.Elevation:F3} ft (id={level.ElementId})");

            var placed = graph.Nodes
                .Select(n => (Node: n, Level: LevelNameOf(n), Elevation: ElevationOf(n)))
                .ToList();

            var withLevel = placed.Where(p => p.Level is not null).ToList();
            sb.AppendLine($"Nodes: {graph.Nodes.Count}; with level: {withLevel.Count}; without: {graph.Nodes.Count - withLevel.Count}");

            var bySource = graph.Nodes
                .GroupBy(SourceOf)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key ?? "(none)"}={g.Count()}");
            sb.AppendLine($"  by source: {Join(bySource)}");

            var byLevel = withLevel
                .GroupBy(p => p.Level!)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key}:{g.Count()}");
            sb.AppendLine($"  by level: {Join(byLevel)}");

            var missing = placed.Where(p => p.Level is null).Take(5).ToList();
            if (missing.Count > 0)
            {
                sb.AppendLine("  nodes without a level (first 5):");
                foreach (var p in missing)
                    sb.AppendLine($"    {p.Node.Id} elem={p.Node.ElementId} kind={p.Node.Kind} cat={p.Node.Category ?? "-"}");
            }

            // The extreme nodes are the ones a riser layout puts at the top and bottom of the
            // sheet, so their level and connector Z are worth reading side by side: a mismatch
            // is the first sign the level chain picked the wrong storey.
            AppendExtreme(sb, "Lowest", withLevel.OrderBy(p => p.Elevation).FirstOrDefault());
            AppendExtreme(sb, "Highest", withLevel.OrderByDescending(p => p.Elevation).FirstOrDefault());
        }
        catch (Exception ex)
        {
            sb.AppendLine($"ERROR: {ex}");
        }
    }

    private static void AppendExtreme(
        StringBuilder sb,
        string label,
        (SysNode Node, string? Level, double Elevation) entry)
    {
        if (entry.Node is null)
        {
            sb.AppendLine($"{label} node: (none)");
            return;
        }

        sb.AppendLine(
            $"{label} node: {entry.Node.Id} elem={entry.Node.ElementId} kind={entry.Node.Kind} " +
            $"level={entry.Level} @ {entry.Elevation:F3} ft; connector Z={DescribeZ(entry.Node)}; " +
            $"source={SourceOf(entry.Node) ?? "(none)"}");
    }

    /// <summary>Height of the node's pipe or connections, which only piping systems record.</summary>
    private static string DescribeZ(SysNode node) =>
        node.Metadata.TryGetValue(PipeData.Z, out var z) && z is not null ? Convert.ToDouble(z).ToString("F3") : "-";

    private static string? LevelNameOf(SysNode node) =>
        node.Metadata.TryGetValue(PipeData.Level, out var v) ? v as string : null;

    private static string? SourceOf(SysNode node) =>
        node.Metadata.TryGetValue(PipeData.LevelSource, out var v) ? v as string : null;

    private static double ElevationOf(SysNode node) =>
        node.Metadata.TryGetValue(PipeData.LevelElevation, out var v) && v is not null
            ? Convert.ToDouble(v)
            : double.NaN;

    private static string Join(IEnumerable<string> parts)
    {
        var text = string.Join(" ", parts);
        return text.Length > 0 ? text : "(none)";
    }
}
