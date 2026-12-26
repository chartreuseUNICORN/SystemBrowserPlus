using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Editing;

/// <summary>
/// Maps an edge the user points at in the schematic back to the physical run(s) it stands for.
/// Always given the full extracted graph, never the compacted one: compaction concatenates
/// parallel runs into a single edge, which loses where one run ends and the next begins.
/// </summary>
public static class RunResolver
{
    /// <summary>
    /// Every run between the anchors <paramref name="fromId"/> and <paramref name="toId"/>, each
    /// ordered in that direction. Pass the ids in the order the edge is DRAWN and a fraction
    /// measured along the drawn curve applies directly, even when the layout reversed the edge.
    /// More than one result means parallel runs, and the caller must ask which one is meant.
    /// Logical (unmodeled) runs are left out: they have no pipe to edit.
    /// </summary>
    public static IReadOnlyList<ConductorRun> BetweenAnchors(SystemGraph graph, string fromId, string toId)
    {
        var index = new Index(graph);
        var runs = new List<ConductorRun>();
        var seenEdges = new HashSet<int>();

        foreach (var edgeIndex in index.EdgesAt(fromId))
        {
            // A run that returns to its own anchor is reachable from both of its ends.
            if (seenEdges.Contains(edgeIndex))
                continue;

            var walk = index.Walk(fromId, edgeIndex);
            seenEdges.UnionWith(walk.EdgeIndexes);
            if (walk.IsModeled && walk.NodeIds[^1] == toId)
                runs.Add(new ConductorRun { NodeIds = walk.NodeIds });
        }

        return runs;
    }

    /// <summary>
    /// The run that contains the single uncompacted edge <paramref name="fromId"/> →
    /// <paramref name="toId"/>, extended both ways to its anchors and ordered in that direction.
    /// Null when there is no such edge, when any part of the run is logical, or when the edge lies
    /// on a cycle with no anchor.
    /// </summary>
    public static ConductorRun? Containing(SystemGraph graph, string fromId, string toId)
    {
        var index = new Index(graph);
        foreach (var edgeIndex in index.EdgesAt(fromId))
        {
            if (index.Other(edgeIndex, fromId) != toId)
                continue;

            var forward = index.Walk(fromId, edgeIndex);
            var backward = index.Walk(toId, edgeIndex);
            if (index.IsPassThrough(forward.NodeIds[^1]) || index.IsPassThrough(backward.NodeIds[^1]))
                return null;
            if (!forward.IsModeled || !backward.IsModeled)
                return null;

            // backward = [to, from, …, start]; drop "to" and "from", which forward already has.
            var nodeIds = backward.NodeIds.Skip(2).Reverse().Concat(forward.NodeIds).ToList();
            return new ConductorRun { NodeIds = nodeIds };
        }

        return null;
    }

    private sealed class Index
    {
        private readonly SystemGraph _graph;
        private readonly Dictionary<string, List<int>> _edgesByNode = new(StringComparer.Ordinal);
        private readonly HashSet<string> _passThrough = new(StringComparer.Ordinal);

        public Index(SystemGraph graph)
        {
            _graph = graph;
            foreach (var node in graph.Nodes)
                _edgesByNode[node.Id] = [];

            for (var i = 0; i < graph.Edges.Count; i++)
            {
                // A self-loop is added twice, so the list length is the undirected degree.
                if (_edgesByNode.TryGetValue(graph.Edges[i].SourceId, out var source))
                    source.Add(i);
                if (_edgesByNode.TryGetValue(graph.Edges[i].TargetId, out var target))
                    target.Add(i);
            }

            foreach (var node in graph.Nodes)
            {
                if (GraphCompactor.IsCollapsible(node, graph.RootNodeId, _edgesByNode[node.Id].Count))
                    _passThrough.Add(node.Id);
            }
        }

        public bool IsPassThrough(string nodeId) => _passThrough.Contains(nodeId);

        public IReadOnlyList<int> EdgesAt(string nodeId) =>
            _edgesByNode.TryGetValue(nodeId, out var edges) ? edges : [];

        public string Other(int edgeIndex, string nodeId)
        {
            var edge = _graph.Edges[edgeIndex];
            return edge.SourceId == nodeId ? edge.TargetId : edge.SourceId;
        }

        /// <summary>
        /// Leaves <paramref name="startId"/> over <paramref name="edgeIndex"/> and continues through
        /// pass-through nodes to the first anchor. On an anchorless cycle it stops where it would
        /// repeat an edge, so the last node is still a pass-through one.
        /// </summary>
        public (List<string> NodeIds, List<int> EdgeIndexes, bool IsModeled) Walk(string startId, int edgeIndex)
        {
            var nodeIds = new List<string> { startId };
            var edgeIndexes = new List<int>();
            var isModeled = true;
            var current = startId;
            var next = edgeIndex;

            while (true)
            {
                edgeIndexes.Add(next);
                isModeled &= _graph.Edges[next].Kind == EdgeKind.Modeled;
                current = Other(next, current);
                nodeIds.Add(current);

                if (!_passThrough.Contains(current))
                    break;

                var continuation = _edgesByNode[current].FindIndex(e => !edgeIndexes.Contains(e));
                if (continuation < 0)
                    break;
                next = _edgesByNode[current][continuation];
            }

            return (nodeIds, edgeIndexes, isModeled);
        }
    }
}
