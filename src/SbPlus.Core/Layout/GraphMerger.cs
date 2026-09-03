using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

public static class GraphMerger
{
    public static SystemGraph Merge(IReadOnlyList<SystemGraph> graphs)
    {
        if (graphs.Count == 0)
            throw new ArgumentException("At least one graph is required.", nameof(graphs));

        if (graphs.Count == 1)
            return graphs[0];

        var first = graphs[0];
        var systemIds = new List<long>();
        var nodesByElementId = new Dictionary<long, SysNode>();
        var edgeKeys = new HashSet<(string SourceId, string TargetId)>();
        var mergedEdges = new List<SysEdge>();

        foreach (var graph in graphs)
        {
            foreach (var id in graph.SystemIds)
                systemIds.Add(id);

            foreach (var node in graph.Nodes)
            {
                nodesByElementId.TryAdd(node.ElementId, node);
            }

            foreach (var edge in graph.Edges)
            {
                if (edgeKeys.Add((edge.SourceId, edge.TargetId)))
                    mergedEdges.Add(edge);
            }
        }

        var rootNodeId = graphs.FirstOrDefault(g => g.RootNodeId != null)?.RootNodeId;

        return new SystemGraph
        {
            SystemTypeName = first.SystemTypeName,
            Discipline = first.Discipline,
            SystemIds = systemIds,
            RootNodeId = rootNodeId,
            Nodes = nodesByElementId.Values.ToList(),
            Edges = mergedEdges,
        };
    }
}
