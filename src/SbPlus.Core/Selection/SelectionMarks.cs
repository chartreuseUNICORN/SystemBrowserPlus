using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;

namespace SbPlus.Core.Selection;

/// <summary>
/// What to mark on a drawing for the elements selected in Revit. The rule is the same for every
/// discipline: a component is marked itself, a pipe, duct or circuit is marked along its lines.
/// </summary>
public sealed class SelectionMarks
{
    /// <summary>Components, which get a border.</summary>
    public required HashSet<string> Components { get; init; }

    /// <summary>
    /// Points on a selected pipe or duct, such as the dots where branches tap it. They take the
    /// colour of its line: a border on each would show one duct as a row of boxes.
    /// </summary>
    public required HashSet<string> RunPoints { get; init; }

    /// <summary>
    /// Lines, by the graph's own source and target ids. The drawing may turn a line around, so use
    /// <see cref="HasLine"/>.
    /// </summary>
    public required HashSet<(string Source, string Target)> Lines { get; init; }

    public bool HasLine(string source, string target) =>
        Lines.Contains((source, target)) || Lines.Contains((target, source));

    /// <summary>The marks for a selection, or null when none of it is on the drawing.</summary>
    public static SelectionMarks? Find(SystemGraph graph, ICollection<long> elementIds)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(elementIds);
        if (elementIds.Count == 0) return null;

        var marks = new SelectionMarks { Components = [], RunPoints = [], Lines = [] };
        var selected = new Dictionary<string, SysNode>();
        foreach (var node in graph.Nodes)
        {
            if (!elementIds.Contains(node.ElementId)) continue;
            selected[node.Id] = node;
            (IsRunPoint(node) ? marks.RunPoints : marks.Components).Add(node.Id);
        }

        foreach (var edge in graph.Edges)
        {
            if (edge.InlineComponents.Any(c => elementIds.Contains(c.ElementId))
                || CircuitOf(edge) is { } circuit && elementIds.Contains(circuit)
                || IsAlongRun(edge.SourceId, edge.SourceEnd, edge.TargetId)
                || IsAlongRun(edge.TargetId, edge.TargetEnd, edge.SourceId))
                marks.Lines.Add((edge.SourceId, edge.TargetId));
        }

        return marks.Components.Count + marks.RunPoints.Count + marks.Lines.Count > 0 ? marks : null;

        // Whether the line leaving this point is the selected pipe or duct itself, and not a branch.
        bool IsAlongRun(string id, EdgeEndpoint? end, string otherId)
        {
            if (!selected.TryGetValue(id, out var point) || !IsRunPoint(point)) return false;
            if (point.Kind == NodeKind.Segment) return true;
            if (selected.TryGetValue(otherId, out var other) && other.ElementId == point.ElementId) return true;
            return end is not null && TapOf(point) is { } tap && end.ConnectorId != tap;
        }
    }

    private static bool IsRunPoint(SysNode node) =>
        node.Kind == NodeKind.Segment || node.Metadata.ContainsKey("TapIndex");

    private static long? TapOf(SysNode node) => Number(node.Metadata, DuctTreeLayout.TapConnectorKey);

    private static long? CircuitOf(SysEdge edge) => Number(edge.Metadata, Electrical.OneLineView.CircuitIdKey);

    private static long? Number(IReadOnlyDictionary<string, object?> metadata, string key) =>
        metadata.TryGetValue(key, out var value) ? value switch { long l => l, int i => i, _ => null } : null;
}
