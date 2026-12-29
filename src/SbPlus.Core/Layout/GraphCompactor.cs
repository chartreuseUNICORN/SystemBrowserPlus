using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Layout;

/// <summary>
/// Collapses chains of pass-through nodes (2-connector pipe/duct segments and fittings)
/// into a single edge that carries those elements as <see cref="InlineComponent"/>s.
/// Pure, Revit-free, post-extraction rewrite in the same family as <see cref="GraphMerger"/>.
/// </summary>
public static class GraphCompactor
{
    private const string CompactKey = "Compact";
    private const string ClosingKey = "Closing";
    private const string ParallelRunsKey = "ParallelRuns";

    /// <summary>
    /// Rewrites <paramref name="graph"/> so every maximal run of COLLAPSIBLE nodes between
    /// two ANCHOR nodes becomes one edge whose <see cref="SysEdge.InlineComponents"/> hold the
    /// run, ordered from <see cref="SysEdge.SourceId"/> to <see cref="SysEdge.TargetId"/>.
    ///
    /// A node is COLLAPSIBLE iff it is a <see cref="NodeKind.Segment"/> or
    /// <see cref="NodeKind.InlineComponent"/>, carries no <see cref="NodeRole"/>
    /// and does not stay visible by itself (<see cref="ShownFittings"/>), has undirected
    /// degree exactly 2, and is not the graph root. Everything else — junctions, equipment,
    /// terminals, apparatus (valves), panels, stubs, role-bearing nodes and the root — is an
    /// ANCHOR and survives as a node.
    ///
    /// Returns the same instance when nothing is collapsible (mirrors
    /// <see cref="GraphMerger.Merge(IReadOnlyList{SystemGraph})"/> for a single graph).
    /// Deterministic and idempotent.
    /// </summary>
    public static SystemGraph Compact(SystemGraph graph)
    {
        var nodesById = new Dictionary<string, SysNode>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            nodesById[node.Id] = node;
        }

        // Adjacency by node id: one entry per edge ENDPOINT, so a self-loop contributes two
        // entries for the same edge and parallel edges contribute one entry each. The list
        // length is therefore the undirected degree.
        var adjacency = new Dictionary<string, List<(int EdgeIndex, string Other)>>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            adjacency[node.Id] = [];
        }

        for (var i = 0; i < graph.Edges.Count; i++)
        {
            var edge = graph.Edges[i];
            if (adjacency.TryGetValue(edge.SourceId, out var src))
            {
                src.Add((i, edge.TargetId));
            }

            if (adjacency.TryGetValue(edge.TargetId, out var tgt))
            {
                tgt.Add((i, edge.SourceId));
            }
        }

        var collapsible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            if (IsCollapsible(node, graph.RootNodeId, adjacency[node.Id].Count))
            {
                collapsible.Add(node.Id);
            }
        }

        if (collapsible.Count == 0)
        {
            return graph;
        }

        var consumedEdges = new bool[graph.Edges.Count];
        var foldedNodes = new HashSet<string>(StringComparer.Ordinal);
        var emitted = new List<SysEdge>();
        var runCounts = new List<int>();
        // One edge per undirected node pair: a compact chain that lands on a pair already
        // emitted is merged into that edge as a parallel run rather than added alongside it.
        var emittedByPair = new Dictionary<(string, string), int>();

        foreach (var node in graph.Nodes)
        {
            if (collapsible.Contains(node.Id))
            {
                continue;
            }

            foreach (var (edgeIndex, otherId) in adjacency[node.Id])
            {
                if (consumedEdges[edgeIndex])
                {
                    continue;
                }

                if (!collapsible.Contains(otherId))
                {
                    // Anchor-to-anchor: copied through untouched.
                    consumedEdges[edgeIndex] = true;
                    AddOrMerge(graph.Edges[edgeIndex], emitted, runCounts, emittedByPair);
                    continue;
                }

                var compact = WalkChain(
                    graph, adjacency, collapsible, consumedEdges, foldedNodes,
                    node.Id, edgeIndex, otherId, nodesById);
                if (compact is not null)
                {
                    AddOrMerge(compact, emitted, runCounts, emittedByPair);
                }
            }
        }

        // Anything still unconsumed is a cycle made only of collapsible nodes: no anchor to
        // hang a compact edge on, so the cycle is left exactly as it was found.
        for (var i = 0; i < graph.Edges.Count; i++)
        {
            if (!consumedEdges[i])
            {
                emitted.Add(graph.Edges[i]);
            }
        }

        return new SystemGraph
        {
            SystemTypeName = graph.SystemTypeName,
            Discipline = graph.Discipline,
            SystemIds = graph.SystemIds,
            RootNodeId = graph.RootNodeId,
            Nodes = graph.Nodes.Where(n => !foldedNodes.Contains(n.Id)).ToList(),
            Edges = emitted,
            CriticalPath = graph.CriticalPath,
            Classifications = graph.Classifications,
            Levels = graph.Levels,
        };
    }

    /// <summary>
    /// First edge whose endpoints are {<paramref name="aId"/>, <paramref name="bId"/>} in either
    /// direction, or null. When the two ids are equal this matches a self-loop.
    /// </summary>
    public static SysEdge? FindEdgeUndirected(SystemGraph graph, string aId, string bId)
    {
        foreach (var edge in graph.Edges)
        {
            if ((edge.SourceId == aId && edge.TargetId == bId) ||
                (edge.SourceId == bId && edge.TargetId == aId))
            {
                return edge;
            }
        }

        return null;
    }

    internal static bool IsCollapsible(SysNode node, string? rootNodeId, int degree) =>
        node.Kind is NodeKind.Segment or NodeKind.InlineComponent
        && !ShownFittings.IsShown(node)
        && node.Role == NodeRole.None
        && degree == 2
        && node.Id != rootNodeId;

    /// <summary>
    /// Walks from <paramref name="startAnchor"/> across <paramref name="firstEdgeIndex"/> and
    /// through collapsible nodes (each has exactly one continuing edge) until an anchor is
    /// reached — possibly the start anchor again, which yields a self-loop. Marks every edge it
    /// crosses consumed and every node it passes folded, then builds the replacement edge.
    /// </summary>
    private static SysEdge? WalkChain(
        SystemGraph graph,
        Dictionary<string, List<(int EdgeIndex, string Other)>> adjacency,
        HashSet<string> collapsible,
        bool[] consumedEdges,
        HashSet<string> foldedNodes,
        string startAnchor,
        int firstEdgeIndex,
        string firstOther,
        Dictionary<string, SysNode> nodesById)
    {
        var walked = new List<int> { firstEdgeIndex };
        var chain = new List<SysNode>();

        var currentEdge = firstEdgeIndex;
        var current = firstOther;
        string? endAnchor = null;

        while (true)
        {
            chain.Add(nodesById[current]);

            var continuation = -1;
            var next = string.Empty;
            foreach (var (edgeIndex, other) in adjacency[current])
            {
                if (edgeIndex != currentEdge)
                {
                    continuation = edgeIndex;
                    next = other;
                    break;
                }
            }

            if (continuation < 0)
            {
                // Degenerate: both endpoints of this collapsible node belong to one edge (a
                // self-loop on the node itself). Unreachable from an anchor in practice; leave
                // the whole run alone rather than emit something half-formed.
                return null;
            }

            currentEdge = continuation;
            current = next;
            walked.Add(currentEdge);

            if (!collapsible.Contains(current))
            {
                endAnchor = current;
                break;
            }
        }

        foreach (var index in walked)
        {
            consumedEdges[index] = true;
        }

        foreach (var node in chain)
        {
            foldedNodes.Add(node.Id);
        }

        // Direction follows the first chain edge, which reproduces the extractor's
        // root-first orientation for the run.
        var firstEdge = graph.Edges[firstEdgeIndex];
        var forward = firstEdge.SourceId == startAnchor;
        var sourceId = forward ? startAnchor : endAnchor!;
        var targetId = forward ? endAnchor! : startAnchor;

        var ordered = forward ? chain : Enumerable.Reverse(chain).ToList();

        // The compact edge attaches where the run attached. Either outer edge may be stored
        // anchor-as-target, so its side is chosen by id, not by position.
        var startEnd = EndAt(graph.Edges[walked[0]], startAnchor);
        var endEnd = EndAt(graph.Edges[walked[^1]], endAnchor!);

        var kind = EdgeKind.Modeled;
        string? colorHex = null;
        long? systemId = null;
        string? systemClassification = null;
        var closing = false;
        var metadata = new Dictionary<string, object?>();
        var walkFlow = FlowSense.Unknown;
        var flowConflict = false;
        var from = startAnchor;

        foreach (var index in walked)
        {
            var edge = graph.Edges[index];

            // Each edge has its own orientation, so flow is compared in walk direction.
            var alongWalk = edge.SourceId == from;
            var sense = alongWalk ? EdgeFlow.Get(edge) : EdgeFlow.Invert(EdgeFlow.Get(edge));
            from = alongWalk ? edge.TargetId : edge.SourceId;
            if (sense != FlowSense.Unknown)
            {
                flowConflict |= walkFlow != FlowSense.Unknown && walkFlow != sense;
                walkFlow = sense;
            }

            if (edge.Kind == EdgeKind.Logical)
            {
                kind = EdgeKind.Logical;
            }

            colorHex ??= edge.ColorHex;
            systemId ??= edge.SystemId;
            systemClassification ??= edge.SystemClassification;

            foreach (var (key, value) in edge.Metadata)
            {
                if (key is CompactKey or ParallelRunsKey or EdgeFlow.Key or PipeData.Length or PipeData.Rise)
                {
                    continue;
                }

                metadata[key] = value;
            }

            PipeData.AddPiece(metadata, edge.Metadata.Where(m => m.Key is PipeData.Length or PipeData.Rise)
                .ToDictionary(m => m.Key, m => m.Value));

            if (IsTrue(edge.Metadata)) closing = true;
        }

        metadata[CompactKey] = true;
        if (flowConflict) walkFlow = FlowSense.Unknown;
        EdgeFlow.Write(metadata, forward ? walkFlow : EdgeFlow.Invert(walkFlow));
        if (closing)
        {
            metadata[ClosingKey] = true;
        }
        else
        {
            metadata.Remove(ClosingKey);
        }

        return new SysEdge
        {
            SourceId = sourceId,
            TargetId = targetId,
            Kind = kind,
            ColorHex = colorHex,
            SourceEnd = forward ? startEnd : endEnd,
            TargetEnd = forward ? endEnd : startEnd,
            SystemId = systemId,
            SystemClassification = systemClassification,
            InlineComponents = BuildInline(ordered),
            Metadata = metadata,
        };
    }

    /// <summary>
    /// The endpoint <paramref name="edge"/> records at <paramref name="anchorId"/>, whichever
    /// side of the edge that node is stored on.
    /// </summary>
    private static EdgeEndpoint? EndAt(SysEdge edge, string anchorId) =>
        edge.SourceId == anchorId ? edge.SourceEnd : edge.TargetEnd;

    private static bool IsTrue(IReadOnlyDictionary<string, object?> metadata) =>
        metadata.TryGetValue(ClosingKey, out var value) && value is true;

    private static List<InlineComponent> BuildInline(IReadOnlyList<SysNode> ordered)
    {
        var components = new List<InlineComponent>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            components.Add(new InlineComponent
            {
                Id = ordered[i].Id,
                ElementId = ordered[i].ElementId,
                Kind = ordered[i].Kind,
                Name = ordered[i].Name,
                Metadata = ordered[i].Metadata,
                T = (i + 1.0) / (ordered.Count + 1),
            });
        }

        return components;
    }

    private static List<InlineComponent> Renumber(IEnumerable<InlineComponent> components)
    {
        var source = components.ToList();
        var result = new List<InlineComponent>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            result.Add(source[i] with { T = (i + 1.0) / (source.Count + 1) });
        }

        return result;
    }

    private static void AddOrMerge(
        SysEdge edge,
        List<SysEdge> emitted,
        List<int> runCounts,
        Dictionary<(string, string), int> emittedByPair)
    {
        var key = UndirectedKey(edge.SourceId, edge.TargetId);

        if (emittedByPair.TryGetValue(key, out var existingIndex))
        {
            var existing = emitted[existingIndex];
            var runs = runCounts[existingIndex] + 1;
            runCounts[existingIndex] = runs;

            var metadata = existing.Metadata.ToDictionary(m => m.Key, m => m.Value);
            metadata[CompactKey] = true;
            metadata[ParallelRunsKey] = runs;

            if (IsTrue(edge.Metadata))
            {
                metadata[ClosingKey] = true;
            }

            // Same orientation as the existing edge, so ends and flow can be compared directly.
            var aligned = edge.SourceId == existing.SourceId ? edge : edge.Reversed();

            // One arrow can only speak for all the runs when they all flow the same way (a pump
            // and its bypass, for instance, do not).
            if (EdgeFlow.Get(aligned) != EdgeFlow.Get(existing))
            {
                EdgeFlow.Write(metadata, FlowSense.Unknown);
            }

            // A pass-through incoming edge (no inline components, not itself a compact chain)
            // carries no run of its own to fold in — it just adds to the run count on the
            // existing edge's pair, whichever edge got there first. Only an incoming compact
            // chain contributes components, appended after what's already there and the whole
            // list renumbered so T still increases from SourceId to TargetId. Either way the
            // existing edge keeps its direction.
            var isPassThrough = edge.InlineComponents.Count == 0 && !edge.Metadata.ContainsKey(CompactKey);

            emitted[existingIndex] = existing with
            {
                Kind = existing.Kind == EdgeKind.Logical || edge.Kind == EdgeKind.Logical
                    ? EdgeKind.Logical
                    : EdgeKind.Modeled,
                // The incoming run is a different physical path, so it only fills gaps.
                SourceEnd = existing.SourceEnd ?? aligned.SourceEnd,
                TargetEnd = existing.TargetEnd ?? aligned.TargetEnd,
                SystemId = existing.SystemId ?? aligned.SystemId,
                SystemClassification = existing.SystemClassification ?? aligned.SystemClassification,
                InlineComponents = isPassThrough
                    ? existing.InlineComponents
                    : Renumber(existing.InlineComponents.Concat(edge.InlineComponents)),
                Metadata = metadata,
            };
            return;
        }

        emitted.Add(edge);
        runCounts.Add(1);
        emittedByPair.TryAdd(key, emitted.Count - 1);
    }

    private static (string, string) UndirectedKey(string sourceId, string targetId) =>
        string.CompareOrdinal(sourceId, targetId) <= 0
            ? (sourceId, targetId)
            : (targetId, sourceId);
}
