using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Shared BFS bookkeeping for the piping and duct extractors: de-duplicated
/// (undirected) edge recording, an element → representative-node-id index, and
/// role stamping. Keeping it here means both extractors close loops identically.
/// </summary>
internal sealed class TraversalState
{
    private readonly SystemGraphBuilder _builder;
    private readonly UndirectedEdgeSet _edges = new();

    /// <summary>Element id → the node id that represents it in the graph.</summary>
    private readonly Dictionary<long, string> _nodeIndex = [];

    private readonly IReadOnlyDictionary<long, NodeRole>? _roles;
    private readonly string _logTag;

    public TraversalState(SystemGraphBuilder builder, IReadOnlyDictionary<long, NodeRole>? roles, string logTag)
    {
        _builder = builder;
        _roles = roles;
        _logTag = logTag;
    }

    public int ClosingEdgeCount { get; private set; }

    /// <summary>
    /// Adds a node and records it as the representative for its element, unless
    /// the element already has one (so a tapped element keeps its first junction).
    /// </summary>
    public void AddNode(
        string nodeId,
        long elementId,
        NodeKind kind,
        string? name,
        string? category,
        Dictionary<string, object?>? metadata)
    {
        if (_roles is not null && _roles.TryGetValue(elementId, out var role) && role != NodeRole.None)
            _builder.AddNode(nodeId, elementId, kind, role, name, category, metadata);
        else
            _builder.AddNode(nodeId, elementId, kind, name, category, metadata);

        if (!_nodeIndex.ContainsKey(elementId))
            _nodeIndex[elementId] = nodeId;
    }

    /// <summary>Adds a tree edge unless the same undirected pair is already present.</summary>
    public void AddEdge(string sourceNodeId, string targetNodeId, EdgeKind kind)
    {
        if (!_edges.TryAdd(sourceNodeId, targetNodeId))
            return;
        _builder.AddEdge(sourceNodeId, targetNodeId, kind);
    }

    /// <summary>
    /// Records the edge back to an already-visited neighbour, which is what turns a
    /// spanning tree back into the looped graph the model actually contains.
    /// No-op when the neighbour has no node yet (visited but skipped, e.g. insulation).
    /// </summary>
    public void AddClosingEdge(string sourceNodeId, long neighborElementId)
    {
        if (!_nodeIndex.TryGetValue(neighborElementId, out var targetNodeId))
            return;
        if (sourceNodeId == targetNodeId)
            return;
        if (!_edges.TryAdd(sourceNodeId, targetNodeId))
            return;

        _builder.AddEdge(sourceNodeId, targetNodeId, EdgeKind.Modeled, null,
            new Dictionary<string, object?> { ["Closing"] = true });
        ClosingEdgeCount++;
        DebugLog.Write(_logTag, $"Closing edge: {sourceNodeId} <-> {targetNodeId}");
    }
}
