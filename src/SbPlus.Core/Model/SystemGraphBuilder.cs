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

    private sealed class EdgeBuilder
    {
        public required string SourceId { get; init; }
        public required string TargetId { get; init; }
        public required EdgeKind Kind { get; init; }
        public string? ColorHex { get; init; }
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

    public int AddEdge(string sourceId, string targetId, EdgeKind kind,
        string? colorHex = null, Dictionary<string, object?>? metadata = null)
    {
        _edges.Add(new EdgeBuilder
        {
            SourceId = sourceId,
            TargetId = targetId,
            Kind = kind,
            ColorHex = colorHex,
            Metadata = metadata,
        });
        return _edges.Count - 1;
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
            Nodes = _nodes.ToList(),
            Edges = edges,
        };
    }
}
