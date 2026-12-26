namespace SbPlus.Core.Model;

public sealed class SystemGraphBuilder
{
    private bool _systemTypeSet;
    private string _systemTypeName = string.Empty;
    private Discipline _discipline;
    private readonly List<long> _systemIds = [];
    private string? _rootNodeId;

    private readonly List<SysNode> _nodes = [];
    private readonly List<EdgeBuilder> _edges = [];
    private readonly List<string> _classifications = [];
    private readonly Dictionary<long, LevelInfo> _levels = [];
    private readonly Dictionary<string, NodeRole> _nodeRoles = [];

    private sealed class EdgeBuilder
    {
        public required string SourceId { get; init; }
        public required string TargetId { get; init; }
        public required EdgeKind Kind { get; init; }
        public string? ColorHex { get; init; }
        public EdgeEndpoint? SourceEnd { get; set; }
        public EdgeEndpoint? TargetEnd { get; set; }
        public long? SystemId { get; init; }
        public string? SystemClassification { get; init; }
        public List<InlineComponent> InlineComponents { get; } = [];
        public Dictionary<string, object?>? Metadata { get; init; }
    }

    public SystemGraphBuilder SetSystemType(string typeName, Discipline discipline)
    {
        _systemTypeName = typeName;
        _discipline = discipline;
        _systemTypeSet = true;
        return this;
    }

    public SystemGraphBuilder AddSystemId(long systemId)
    {
        _systemIds.Add(systemId);
        return this;
    }

    public SystemGraphBuilder SetRootNodeId(string rootNodeId)
    {
        _rootNodeId = rootNodeId;
        return this;
    }

    /// <summary>
    /// Records a Revit MEPSystemClassification name contributing to this graph.
    /// Null/empty values and duplicates are ignored.
    /// </summary>
    public SystemGraphBuilder AddClassification(string classification)
    {
        if (!string.IsNullOrEmpty(classification) && !_classifications.Contains(classification))
        {
            _classifications.Add(classification);
        }

        return this;
    }

    /// <summary>
    /// Records a building level of the source document. Levels are keyed by
    /// <see cref="LevelInfo.ElementId"/> (adding the same level twice keeps the first) and
    /// <see cref="Build"/> emits them ascending by <see cref="LevelInfo.Elevation"/> regardless
    /// of the order they arrive in.
    /// </summary>
    public SystemGraphBuilder AddLevel(LevelInfo level)
    {
        _levels.TryAdd(level.ElementId, level);
        return this;
    }

    /// <summary>
    /// Assigns a <see cref="NodeRole"/> to an already- or later-added node.
    /// The node id is validated at <see cref="Build"/> time.
    /// </summary>
    public SystemGraphBuilder SetNodeRole(string nodeId, NodeRole role)
    {
        _nodeRoles[nodeId] = role;
        return this;
    }

    public SystemGraphBuilder AddNode(
        string id,
        long elementId,
        NodeKind kind,
        string? name = null,
        string? category = null,
        Dictionary<string, object?>? metadata = null)
    {
        _nodes.Add(new SysNode
        {
            Id = id,
            ElementId = elementId,
            Kind = kind,
            Name = name,
            Category = category,
            Metadata = metadata is null
                ? new Dictionary<string, object?>()
                : new Dictionary<string, object?>(metadata),
        });
        return this;
    }

    public SystemGraphBuilder AddNode(
        string id,
        long elementId,
        NodeKind kind,
        NodeRole role,
        string? name = null,
        string? category = null,
        Dictionary<string, object?>? metadata = null)
    {
        AddNode(id, elementId, kind, name, category, metadata);
        return SetNodeRole(id, role);
    }

    /// <summary>
    /// Adds an edge and returns its index, which <see cref="AddInlineComponent"/> and
    /// <see cref="SetEdgeEnds"/> address it by. <paramref name="sourceEnd"/> describes the
    /// connector on <paramref name="sourceId"/>'s element and <paramref name="targetEnd"/>
    /// the one on <paramref name="targetId"/>'s; leave either null when it is not known.
    /// </summary>
    public int AddEdge(string sourceId, string targetId, EdgeKind kind,
        string? colorHex = null, Dictionary<string, object?>? metadata = null,
        EdgeEndpoint? sourceEnd = null, EdgeEndpoint? targetEnd = null,
        long? systemId = null, string? systemClassification = null)
    {
        _edges.Add(new EdgeBuilder
        {
            SourceId = sourceId,
            TargetId = targetId,
            Kind = kind,
            ColorHex = colorHex,
            Metadata = metadata,
            SourceEnd = sourceEnd,
            TargetEnd = targetEnd,
            SystemId = systemId,
            SystemClassification = systemClassification,
        });
        return _edges.Count - 1;
    }

    /// <summary>
    /// Overwrites the endpoints of an already-added edge, for callers that only learn the
    /// far-side connector after the edge exists. Passing null clears that end.
    /// </summary>
    public SystemGraphBuilder SetEdgeEnds(int edgeIndex, EdgeEndpoint? sourceEnd, EdgeEndpoint? targetEnd)
    {
        _edges[edgeIndex].SourceEnd = sourceEnd;
        _edges[edgeIndex].TargetEnd = targetEnd;
        return this;
    }

    public SystemGraphBuilder AddInlineComponent(
        int edgeIndex,
        string id,
        long elementId,
        NodeKind kind,
        string? name,
        double t)
    {
        _edges[edgeIndex].InlineComponents.Add(new InlineComponent
        {
            Id = id,
            ElementId = elementId,
            Kind = kind,
            Name = name,
            T = t,
        });
        return this;
    }

    public SystemGraph Build()
    {
        if (!_systemTypeSet)
        {
            throw new InvalidOperationException("System type has not been set. Call SetSystemType() before Build().");
        }

        var seenIds = new HashSet<string>();
        foreach (var node in _nodes)
        {
            if (!seenIds.Add(node.Id))
            {
                throw new ArgumentException($"Duplicate node id: '{node.Id}'.");
            }
        }

        foreach (var edge in _edges)
        {
            foreach (var inline in edge.InlineComponents)
            {
                if (inline.T is < 0.0 or > 1.0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(inline.T),
                        inline.T,
                        $"Inline component '{inline.Id}' has t={inline.T}, which is outside the range [0, 1].");
                }
            }
        }

        var nodeIds = new HashSet<string>(_nodes.Select(n => n.Id));
        foreach (var roleNodeId in _nodeRoles.Keys)
        {
            if (!nodeIds.Contains(roleNodeId))
            {
                throw new InvalidOperationException(
                    $"Node role was set for id '{roleNodeId}', which does not reference an existing node.");
            }
        }

        foreach (var edge in _edges)
        {
            if (!nodeIds.Contains(edge.SourceId))
            {
                throw new ArgumentException($"Edge source id '{edge.SourceId}' does not reference an existing node.");
            }

            if (!nodeIds.Contains(edge.TargetId))
            {
                throw new ArgumentException($"Edge target id '{edge.TargetId}' does not reference an existing node.");
            }
        }

        var edges = _edges
            .Select(e => new SysEdge
            {
                SourceId = e.SourceId,
                TargetId = e.TargetId,
                Kind = e.Kind,
                ColorHex = e.ColorHex,
                SourceEnd = e.SourceEnd,
                TargetEnd = e.TargetEnd,
                SystemId = e.SystemId,
                SystemClassification = e.SystemClassification,
                InlineComponents = e.InlineComponents.ToList(),
                Metadata = e.Metadata is not null
                    ? new Dictionary<string, object?>(e.Metadata)
                    : new Dictionary<string, object?>(),
            })
            .ToList();

        return new SystemGraph
        {
            SystemTypeName = _systemTypeName,
            Discipline = _discipline,
            SystemIds = _systemIds.ToList(),
            RootNodeId = _rootNodeId,
            Nodes = _nodes
                .Select(n => _nodeRoles.TryGetValue(n.Id, out var role) ? n with { Role = role } : n)
                .ToList(),
            Edges = edges,
            Classifications = _classifications.ToList(),
            Levels = _levels.Values
                .OrderBy(l => l.Elevation)
                .ThenBy(l => l.ElementId)
                .ToList(),
        };
    }
}
