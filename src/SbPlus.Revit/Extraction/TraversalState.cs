using SbPlus.Core.Model;
using SbPlus.Core.Riser;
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

    /// <summary>(split element, neighbour) → the junction of the split element that neighbour joins.</summary>
    private readonly Dictionary<(long ElementId, long NeighborId), string> _ports = [];

    /// <summary>(split element, neighbour at its end) → facts about the piece of it in between.</summary>
    private readonly Dictionary<(long ElementId, long NeighborId), Dictionary<string, object?>> _pieces = [];

    private readonly Dictionary<string, long> _elementOf = new(StringComparer.Ordinal);

    /// <summary>Junction of a split element → the connector id of its own tap (null = unreadable).</summary>
    private readonly Dictionary<string, int?> _tapConnectors = [];

    private readonly IReadOnlyDictionary<long, NodeRole>? _roles;
    private readonly string _logTag;

    public TraversalState(SystemGraphBuilder builder, IReadOnlyDictionary<long, NodeRole>? roles, string logTag)
    {
        _builder = builder;
        _roles = roles;
        _logTag = logTag;
    }

    /// <summary>Stamped on every edge as <see cref="PipeData.Side"/> when the system has one.</summary>
    public string? Side { get; init; }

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

        _elementOf[nodeId] = elementId;
        if (!_nodeIndex.ContainsKey(elementId))
            _nodeIndex[elementId] = nodeId;
    }

    /// <summary>
    /// Records which node of an element that was split into several junctions a neighbour joins.
    /// </summary>
    public void RegisterPort(long elementId, long neighborElementId, string nodeId) =>
        _ports[(elementId, neighborElementId)] = nodeId;

    public string? FindPort(long elementId, long neighborElementId) =>
        _ports.GetValueOrDefault((elementId, neighborElementId));

    /// <summary>
    /// Records the end piece of a split pipe. A split pipe has no node of its own, so its length
    /// and size go on the edges between its junctions and neighbours.
    /// </summary>
    public void RegisterPiece(long elementId, long neighborElementId, Dictionary<string, object?> facts) =>
        _pieces[(elementId, neighborElementId)] = facts;

    /// <summary>Records the tap a junction stands for, so a closing edge never claims another connector there.</summary>
    public void RegisterTap(string junctionId, int? tapConnectorId) =>
        _tapConnectors[junctionId] = tapConnectorId;

    /// <summary>Adds a tree edge unless the same undirected pair is already present.</summary>
    public void AddEdge(string sourceNodeId, string targetNodeId, EdgeKind kind, EdgeEnds ends,
        FlowSense flow = FlowSense.Unknown, Dictionary<string, object?>? piece = null)
    {
        if (!_edges.TryAdd(sourceNodeId, targetNodeId))
            return;
        var metadata = PipeMetadata(sourceNodeId, targetNodeId, piece);
        EdgeFlow.Write(metadata, flow);
        _builder.AddEdge(sourceNodeId, targetNodeId, kind, null, metadata,
            ends.Source, ends.Target, ends.SystemId, ends.Classification);
    }

    /// <summary>
    /// Records the edge back to an already-visited neighbour, which is what turns a
    /// spanning tree back into the looped graph the model actually contains.
    /// No-op when the neighbour has no node yet (visited but skipped, e.g. insulation).
    /// On a split element the target connector is kept only when it is the tap of the junction the
    /// neighbour was registered at; a fallback junction or an end of the run leaves it null.
    /// </summary>
    public void AddClosingEdge(string sourceNodeId, long sourceElementId, long neighborElementId, FlowSense flow,
        EdgeEnds ends)
    {
        var port = FindPort(neighborElementId, sourceElementId);
        var targetNodeId = port ?? _nodeIndex.GetValueOrDefault(neighborElementId);
        if (targetNodeId is null)
            return;
        if (sourceNodeId == targetNodeId)
            return;
        if (!_edges.TryAdd(sourceNodeId, targetNodeId))
            return;

        var targetEnd = ends.Target;
        if (_tapConnectors.TryGetValue(targetNodeId, out var tapId)
            && (port is null || targetEnd?.ConnectorId != tapId))
            targetEnd = null;

        var metadata = PipeMetadata(sourceNodeId, targetNodeId, null);
        metadata["Closing"] = true;
        EdgeFlow.Write(metadata, flow);
        _builder.AddEdge(sourceNodeId, targetNodeId, EdgeKind.Modeled, null, metadata,
            ends.Source, targetEnd, ends.SystemId, ends.Classification);
        ClosingEdgeCount++;
        DebugLog.Write(_logTag, $"Closing edge: {sourceNodeId} <-> {targetNodeId}");
    }

    private Dictionary<string, object?> PipeMetadata(string sourceNodeId, string targetNodeId, Dictionary<string, object?>? piece)
    {
        var metadata = new Dictionary<string, object?>();
        if (Side is not null) metadata[PipeData.Side] = Side;
        if (piece is not null) PipeData.AddPiece(metadata, piece);
        else if (_elementOf.TryGetValue(sourceNodeId, out var source) && _elementOf.TryGetValue(targetNodeId, out var target))
        {
            if (_pieces.TryGetValue((source, target), out var atSource)) PipeData.AddPiece(metadata, atSource);
            if (_pieces.TryGetValue((target, source), out var atTarget)) PipeData.AddPiece(metadata, atTarget);
        }

        return metadata;
    }
}
