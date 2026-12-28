using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Layout;

/// <summary>
/// Where a drawing of a branching piping system starts: where a supply comes in, where drainage
/// leaves, and where a vent ends in the open air. Told from the direction of flow, and from open pipe
/// ends when the model does not give one.
/// </summary>
public static class SystemStart
{
    /// <summary>Null when nothing in the graph says more than its own root does.</summary>
    public static string? Find(SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        bool Is(string kind) => graph.Classifications.Any(c => c?.StartsWith(kind, StringComparison.OrdinalIgnoreCase) == true);
        var isDrain = Is("Sanitary");
        var isVent = !isDrain && Is("Vent");

        var lines = graph.Nodes.ToDictionary(n => n.Id, _ => new List<FlowSense>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!lines.TryGetValue(edge.SourceId, out var source) || !lines.TryGetValue(edge.TargetId, out var target)) continue;
            // Forward means away from this node.
            var flow = EdgeFlow.Get(edge);
            source.Add(flow);
            target.Add(EdgeFlow.Invert(flow));
        }

        var reach = PartSizes(graph);
        var ends = graph.Nodes.Where(n => lines[n.Id].Count > 0).ToList();
        // The whole system flows out of a supply's source and into a drain's outlet.
        var wanted = isDrain ? FlowSense.Reverse : FlowSense.Forward;
        if (!isVent && First(ends.Where(n => lines[n.Id].All(f => f == wanted))) is { } byFlow)
            return byFlow;

        return First(ends.Where(n => lines[n.Id].Count == 1 && lines[n.Id][0] != EdgeFlow.Invert(wanted) && n.Kind == NodeKind.Segment));

        // In the largest part, the lowest one, or the highest for a vent.
        string? First(IEnumerable<SysNode> nodes) => nodes
            .OrderByDescending(n => reach[n.Id])
            .ThenBy(n => (isVent ? -1 : 1) * (Height(n) ?? double.MaxValue / 2))
            .ThenBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .FirstOrDefault()?.Id;
    }

    /// <summary>The graph with its root where the drawing should start, or as it is when that is not known.</summary>
    public static SystemGraph Apply(SystemGraph graph) =>
        Find(graph) is { } start && start != graph.RootNodeId ? graph with { RootNodeId = start } : graph;

    private static double? Height(SysNode node) =>
        PipeData.Number(node.Metadata, PipeData.Z) ?? PipeData.Number(node.Metadata, PipeData.LevelElevation);

    /// <summary>How many nodes are connected to each node.</summary>
    private static Dictionary<string, int> PartSizes(SystemGraph graph)
    {
        var next = graph.Nodes.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!next.ContainsKey(edge.SourceId) || !next.ContainsKey(edge.TargetId)) continue;
            next[edge.SourceId].Add(edge.TargetId);
            next[edge.TargetId].Add(edge.SourceId);
        }

        var sizes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var start in graph.Nodes)
        {
            if (sizes.ContainsKey(start.Id)) continue;
            var part = new List<string> { start.Id };
            var seen = new HashSet<string>(StringComparer.Ordinal) { start.Id };
            for (var i = 0; i < part.Count; i++)
                part.AddRange(next[part[i]].Where(seen.Add));
            foreach (var id in part) sizes[id] = part.Count;
        }

        return sizes;
    }
}
