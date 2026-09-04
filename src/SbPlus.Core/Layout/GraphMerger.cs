using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

public static class GraphMerger
{
    public static SystemGraph Merge(IReadOnlyList<SystemGraph> graphs) =>
        Merge(graphs, out _);

    /// <summary>
    /// Merges <paramref name="graphs"/> and reports non-fatal ambiguities in
    /// <paramref name="warnings"/>. Core has no logger, so conflicts that are resolved
    /// silently by a first-wins rule are surfaced here instead. Currently reported:
    /// two graphs giving the same node id different non-<see cref="NodeRole.None"/> roles,
    /// as <c>"role conflict on &lt;nodeId&gt;: &lt;kept&gt; vs &lt;ignored&gt;"</c>.
    /// </summary>
    public static SystemGraph Merge(IReadOnlyList<SystemGraph> graphs, out IReadOnlyList<string> warnings)
    {
        if (graphs.Count == 0)
            throw new ArgumentException("At least one graph is required.", nameof(graphs));

        if (graphs.Count == 1)
        {
            warnings = [];
            return graphs[0];
        }

        var warningList = new List<string>();
        warnings = warningList;

        var first = graphs[0];
        var systemIds = new List<long>();
        // Node IDENTITY is Id, not ElementId: virtual tap junctions (elem_<id>_j0, _j1, …)
        // share one ElementId, so keying dedupe on ElementId would drop nodes that edges
        // still reference. First-seen wins; insertion order is preserved.
        var nodesById = new Dictionary<string, SysNode>(StringComparer.Ordinal);
        var nodeOrder = new List<string>();
        var classifications = new List<string>();
        // Undirected: an edge is keyed on its endpoint pair regardless of direction,
        // so B->A is dropped when A->B was already added. Self-loops key on (A, A).
        var edgeKeys = new HashSet<(string, string)>();
        var mergedEdges = new List<SysEdge>();

        foreach (var graph in graphs)
        {
            foreach (var id in graph.SystemIds)
                systemIds.Add(id);

            foreach (var classification in graph.Classifications)
            {
                if (!string.IsNullOrEmpty(classification) && !classifications.Contains(classification))
                    classifications.Add(classification);
            }

            foreach (var node in graph.Nodes)
            {
                if (!nodesById.TryGetValue(node.Id, out var kept))
                {
                    nodesById.Add(node.Id, node);
                    nodeOrder.Add(node.Id);
                }
                else if (kept.Role == NodeRole.None && node.Role != NodeRole.None)
                {
                    // Keep the first node (edges resolve against it); take only the role.
                    nodesById[node.Id] = kept with { Role = node.Role };
                }
                else if (node.Role != NodeRole.None && node.Role != kept.Role)
                {
                    warningList.Add($"role conflict on {node.Id}: {kept.Role} vs {node.Role}");
                }
            }

            foreach (var edge in graph.Edges)
            {
                if (edgeKeys.Add(UndirectedKey(edge.SourceId, edge.TargetId)))
                    mergedEdges.Add(edge);
            }
        }

        var rootNodeId = graphs.FirstOrDefault(g => g.RootNodeId != null)?.RootNodeId;
        var criticalPath = graphs.FirstOrDefault(g => g.CriticalPath != null)?.CriticalPath;

        return new SystemGraph
        {
            SystemTypeName = first.SystemTypeName,
            Discipline = first.Discipline,
            SystemIds = systemIds,
            RootNodeId = rootNodeId,
            Nodes = nodeOrder.Select(id => nodesById[id]).ToList(),
            Edges = mergedEdges,
            CriticalPath = criticalPath,
            Classifications = classifications,
        };
    }

    private static (string, string) UndirectedKey(string sourceId, string targetId)
    {
        return string.CompareOrdinal(sourceId, targetId) <= 0
            ? (sourceId, targetId)
            : (targetId, sourceId);
    }
}
