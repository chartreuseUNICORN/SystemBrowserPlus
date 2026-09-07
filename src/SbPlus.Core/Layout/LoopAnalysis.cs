using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

/// <summary>
/// Splits the pumps of a hydronic graph into ordered process stages, so a layout can give
/// each stage its own column (source → primary pumps → decoupler → secondary pumps → loads)
/// instead of collapsing every pump into one.
/// </summary>
/// <remarks>
/// Despite the name, NO cycle basis is computed here. A cycle basis was rejected because
/// (1) it is not unique — which cycles come back depends on node iteration order, the same
/// non-determinism that makes <c>Metadata["Closing"]</c> unusable as a signal; (2) a pump
/// typically lies on several cycles, so "assign a pump to a cycle" is ill-defined; and
/// (3) in the live-verified base case the one cycle carrying both pumps is the parallel-pump
/// bypass, which contains no <see cref="NodeRole.HeatTransfer"/> node, so a
/// "primary = the cycle containing the source" rule would label the real primary pumps
/// secondary. What is computed instead is a <em>process position</em> per pump from shortest
/// undirected hop distances to the heat-transfer sources and to the loads — graph invariants
/// that do not depend on node or edge insertion order. The analysis never reads edge
/// <c>Metadata</c> (so never <c>"Closing"</c>), edge <c>Kind</c>, or edge direction.
/// The name is kept for continuity with PROJECT-STATUS item 4b.
///
/// Known limitation: undirected BFS can reach a secondary pump backwards along the return
/// rail, which <em>compresses</em> — but never inverts — stage separation. Measuring along
/// supply-classified edges only would fix it and needs per-edge system tagging after
/// <see cref="GraphMerger"/>; that is deferred.
/// </remarks>
public static class LoopAnalysis
{
    /// <summary>
    /// Maximum gap in process position between two consecutive pumps that still keeps them in
    /// the same stage. Single-linkage: the split happens only when the gap is STRICTLY greater,
    /// so a gap exactly equal to the tolerance merges — biased toward the existing one-column
    /// rendering. Derived from synthetic topology arithmetic, not from a measured plant.
    /// </summary>
    public const double DefaultPositionTolerance = 0.2;

    /// <summary>
    /// Groups the <see cref="NodeRole.Pump"/> nodes of <paramref name="graph"/> into process
    /// stages ordered from the sources toward the loads. Pumps whose position could not be
    /// anchored (no path to either end of the process) are returned as one trailing group with
    /// <see cref="PumpGroup.IsAnchored"/> false. A graph with no pumps yields an empty list.
    /// </summary>
    /// <param name="graph">The graph to analyse. Only nodes, edges and roles are read.</param>
    /// <param name="positionTolerance">
    /// The single-linkage split threshold; see <see cref="DefaultPositionTolerance"/>.
    /// </param>
    public static IReadOnlyList<PumpGroup> GroupPumps(
        SystemGraph graph,
        double positionTolerance = DefaultPositionTolerance)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var positions = ComputePumpPositions(graph);
        if (positions.Count == 0)
            return [];

        var anchored = positions.Where(p => p.IsAnchored).ToList();
        var unanchored = positions.Where(p => !p.IsAnchored).ToList();

        var groups = new List<PumpGroup>();
        var current = new List<PumpPosition>();

        foreach (var position in anchored)
        {
            if (current.Count > 0 && position.Position - current[^1].Position > positionTolerance)
            {
                groups.Add(ToGroup(groups.Count, current, isAnchored: true));
                current = [];
            }

            current.Add(position);
        }

        if (current.Count > 0)
            groups.Add(ToGroup(groups.Count, current, isAnchored: true));

        if (unanchored.Count > 0)
            groups.Add(ToGroup(groups.Count, unanchored, isAnchored: false));

        return groups;
    }

    /// <summary>
    /// Computes the process position of every <see cref="NodeRole.Pump"/> node, sorted by
    /// ascending <see cref="PumpPosition.Position"/> then <c>ElementId</c> then ordinal
    /// <c>Id</c>, so no ordering depends on the order nodes or edges were added.
    ///
    /// The position is a 0..1 reading of "how far through the process" a pump sits, from the
    /// shortest undirected hop distances <c>dS</c> (to the nearest heat-transfer source) and
    /// <c>dL</c> (to the nearest load). One scaling mode is chosen for the whole graph, in
    /// this order: (A) some pump has both distances → <c>dS / (dS + dL)</c>;
    /// (B) some pump has <c>dS</c> only → <c>dS / maxDs</c>; (C) <c>dL</c> only →
    /// <c>1 − dL / maxDl</c>; (D) neither → position 0 and every pump unanchored.
    /// A pump lacking the distances its mode needs is reported unanchored at position 0.
    /// </summary>
    /// <param name="graph">The graph to analyse. Only nodes, edges and roles are read.</param>
    public static IReadOnlyList<PumpPosition> ComputePumpPositions(SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var pumps = graph.Nodes.Where(n => n.Role == NodeRole.Pump).ToList();
        if (pumps.Count == 0)
            return [];

        var adjacency = BuildAdjacency(graph);
        var distanceFromSource = BreadthFirstDistances(
            adjacency, graph.Nodes.Where(n => n.Role == NodeRole.HeatTransfer).Select(n => n.Id));
        var distanceToLoad = BreadthFirstDistances(
            adjacency, graph.Nodes.Where(n => n.Role == NodeRole.Load).Select(n => n.Id));

        var measured = pumps
            .Select(pump => (
                Pump: pump,
                FromSource: Distance(distanceFromSource, pump.Id),
                ToLoad: Distance(distanceToLoad, pump.Id)))
            .ToList();

        var mode = ResolveScalingMode(measured);
        double maxFromSource = measured.Where(m => m.FromSource.HasValue).Select(m => (double)m.FromSource!.Value)
            .DefaultIfEmpty(0).Max();
        double maxToLoad = measured.Where(m => m.ToLoad.HasValue).Select(m => (double)m.ToLoad!.Value)
            .DefaultIfEmpty(0).Max();

        var result = new List<PumpPosition>(measured.Count);
        foreach (var (pump, fromSource, toLoad) in measured)
        {
            var (position, isAnchored) = mode switch
            {
                ScalingMode.SourceAndLoad when fromSource.HasValue && toLoad.HasValue =>
                    (Ratio(fromSource.Value, fromSource.Value + toLoad.Value), true),
                ScalingMode.SourceOnly when fromSource.HasValue =>
                    (Ratio(fromSource.Value, maxFromSource), true),
                ScalingMode.LoadOnly when toLoad.HasValue =>
                    (1.0 - Ratio(toLoad.Value, maxToLoad), true),
                _ => (0.0, false),
            };

            result.Add(new PumpPosition
            {
                Pump = pump,
                DistanceFromSource = fromSource,
                DistanceToLoad = toLoad,
                Position = position,
                IsAnchored = isAnchored,
            });
        }

        result.Sort((a, b) =>
        {
            int byPosition = a.Position.CompareTo(b.Position);
            if (byPosition != 0)
                return byPosition;

            int byElementId = a.Pump.ElementId.CompareTo(b.Pump.ElementId);
            return byElementId != 0 ? byElementId : string.CompareOrdinal(a.Pump.Id, b.Pump.Id);
        });

        return result;
    }

    /// <summary>How pump positions are scaled onto 0..1 for the whole graph.</summary>
    private enum ScalingMode
    {
        /// <summary>At least one pump reaches both a source and a load.</summary>
        SourceAndLoad,

        /// <summary>No pump reaches a load, but at least one reaches a source.</summary>
        SourceOnly,

        /// <summary>No pump reaches a source, but at least one reaches a load.</summary>
        LoadOnly,

        /// <summary>No pump reaches either anchor; every pump is unanchored.</summary>
        Unanchored,
    }

    private static ScalingMode ResolveScalingMode(
        List<(SysNode Pump, int? FromSource, int? ToLoad)> measured)
    {
        if (measured.Any(m => m.FromSource.HasValue && m.ToLoad.HasValue))
            return ScalingMode.SourceAndLoad;
        if (measured.Any(m => m.FromSource.HasValue))
            return ScalingMode.SourceOnly;
        if (measured.Any(m => m.ToLoad.HasValue))
            return ScalingMode.LoadOnly;
        return ScalingMode.Unanchored;
    }

    /// <summary>Divides guarding against a zero denominator (all-at-the-anchor graphs).</summary>
    private static double Ratio(double numerator, double denominator) =>
        denominator > 0 ? numerator / denominator : 0.0;

    private static int? Distance(Dictionary<string, int> distances, string nodeId) =>
        distances.TryGetValue(nodeId, out var d) ? d : null;

    private static PumpGroup ToGroup(int index, List<PumpPosition> members, bool isAnchored) =>
        new()
        {
            Index = index,
            Pumps = [.. members
                .Select(m => m.Pump)
                .OrderBy(p => p.ElementId)
                .ThenBy(p => p.Id, StringComparer.Ordinal)],
            Position = members[0].Position,
            IsAnchored = isAnchored,
        };

    /// <summary>
    /// Undirected adjacency keyed on node id. Edge endpoints that are not in
    /// <see cref="SystemGraph.Nodes"/> are skipped, exactly as
    /// <c>MsaglGraphAdapter.OrientEdgesFromRoot</c> does.
    /// </summary>
    private static Dictionary<string, List<string>> BuildAdjacency(SystemGraph graph)
    {
        var adjacency = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            adjacency[node.Id] = [];

        foreach (var edge in graph.Edges)
        {
            if (!adjacency.ContainsKey(edge.SourceId) || !adjacency.ContainsKey(edge.TargetId))
                continue;

            adjacency[edge.SourceId].Add(edge.TargetId);
            adjacency[edge.TargetId].Add(edge.SourceId);
        }

        return adjacency;
    }

    /// <summary>
    /// Multi-source BFS: the shortest hop count from any of <paramref name="seeds"/> to each
    /// reachable node. Unreachable nodes are absent from the result. Shortest paths are graph
    /// invariants, so the result does not depend on the order seeds or edges arrive in.
    /// </summary>
    private static Dictionary<string, int> BreadthFirstDistances(
        Dictionary<string, List<string>> adjacency,
        IEnumerable<string> seeds)
    {
        var distances = new Dictionary<string, int>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        foreach (var seed in seeds)
        {
            if (adjacency.ContainsKey(seed) && distances.TryAdd(seed, 0))
                queue.Enqueue(seed);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            int next = distances[current] + 1;
            foreach (var neighbor in adjacency[current])
            {
                if (distances.TryAdd(neighbor, next))
                    queue.Enqueue(neighbor);
            }
        }

        return distances;
    }
}

/// <summary>
/// One process stage: the pumps that sit at effectively the same position in the process,
/// to be pinned to a single layout column.
/// </summary>
public sealed record PumpGroup
{
    /// <summary>
    /// Zero-based stage index, ascending from the sources toward the loads. An unanchored
    /// group, when present, is always last.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>The stage's pumps, ordered by ascending <c>ElementId</c> then ordinal <c>Id</c>.</summary>
    public required IReadOnlyList<SysNode> Pumps { get; init; }

    /// <summary>
    /// The stage's process position (0 at the sources, 1 at the loads): the position of the
    /// first member in position order.
    /// </summary>
    public required double Position { get; init; }

    /// <summary>
    /// False when the group's pumps have no path to a source or a load, so their
    /// <see cref="Position"/> carries no process meaning and the group must not be ordered
    /// against the anchored stages.
    /// </summary>
    public required bool IsAnchored { get; init; }
}

/// <summary>The measured process position of a single pump.</summary>
public sealed record PumpPosition
{
    /// <summary>The pump node.</summary>
    public required SysNode Pump { get; init; }

    /// <summary>
    /// Shortest undirected hop count to the nearest <see cref="NodeRole.HeatTransfer"/> node,
    /// or null when no source is reachable.
    /// </summary>
    public required int? DistanceFromSource { get; init; }

    /// <summary>
    /// Shortest undirected hop count to the nearest <see cref="NodeRole.Load"/> node, or null
    /// when no load is reachable.
    /// </summary>
    public required int? DistanceToLoad { get; init; }

    /// <summary>Process position on 0..1: 0 at the sources, 1 at the loads.</summary>
    public required double Position { get; init; }

    /// <summary>
    /// False when the graph's scaling mode could not be applied to this pump, in which case
    /// <see cref="Position"/> is 0 and meaningless.
    /// </summary>
    public required bool IsAnchored { get; init; }
}
