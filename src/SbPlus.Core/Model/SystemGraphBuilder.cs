namespace SbPlus.Core.Model;

public sealed class SystemGraphBuilder
{
    private bool _systemSet;
    private long _systemId;
    private string _systemName = string.Empty;
    private Discipline _discipline;

    private readonly List<SysNode> _nodes = [];
    private readonly List<EdgeBuilder> _edges = [];

    private sealed class EdgeBuilder
    {
        public required string SourceId { get; init; }
        public required string TargetId { get; init; }
        public required EdgeKind Kind { get; init; }
        public List<InlineComponent> InlineComponents { get; } = [];
    }

    public SystemGraphBuilder SetSystem(long systemId, string systemName, Discipline discipline)
    {
        _systemId = systemId;
        _systemName = systemName;
        _discipline = discipline;
        _systemSet = true;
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

    public int AddEdge(string sourceId, string targetId, EdgeKind kind)
    {
        _edges.Add(new EdgeBuilder
        {
            SourceId = sourceId,
            TargetId = targetId,
            Kind = kind,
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
        if (!_systemSet)
        {
            throw new InvalidOperationException("System info has not been set. Call SetSystem() before Build().");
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
                InlineComponents = e.InlineComponents.ToList(),
            })
            .ToList();

        return new SystemGraph
        {
            SystemId = _systemId,
            SystemName = _systemName,
            Discipline = _discipline,
            Nodes = _nodes.ToList(),
            Edges = edges,
        };
    }
}
