using SbPlus.Core.Model;
using static SbPlus.Core.Layout.JunctionRun;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// A piping or duct graph read outwards from its root, with the straight way on and the branches told apart at
/// every node. Loops are cut where the search meets itself; the closing line is still drawn.
/// </summary>
internal sealed class RunTree
{
    /// <summary>Drawings nest one call per branch, so what hangs on more branches than this becomes a part of its own.</summary>
    internal const int MaxDepth = 100;

    private readonly Dictionary<string, SysNode> _nodes;
    private readonly Dictionary<string, List<SysEdge>> _edges;
    private readonly Dictionary<string, SysEdge> _arrival = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SysEdge>> _onward = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _size = new(StringComparer.Ordinal);
    private readonly HashSet<string> _guessed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _straight = new(StringComparer.Ordinal);

    /// <summary>One node per separate part, the graph's own root first.</summary>
    public List<string> Roots { get; } = [];

    /// <param name="levelOf">The floor of every node, for a drawing in which a pipe to another floor is a branch as well.</param>
    public RunTree(SystemGraph graph, IReadOnlyDictionary<string, int>? levelOf = null)
    {
        _nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        _edges = _nodes.Keys.ToDictionary(id => id, _ => new List<SysEdge>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (edge.SourceId == edge.TargetId || !_nodes.ContainsKey(edge.SourceId) || !_nodes.ContainsKey(edge.TargetId)) continue;
            _edges[edge.SourceId].Add(edge);
            _edges[edge.TargetId].Add(edge);
        }

        // Extraction points edges away from where it started, so a node nothing points at is a start.
        var fed = graph.Edges.Select(e => e.TargetId).ToHashSet(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var start in graph.Nodes.OrderBy(n => n.Id != graph.RootNodeId).ThenBy(n => fed.Contains(n.Id))
                     .ThenByDescending(n => n.Kind == NodeKind.Equipment).ThenBy(n => n.ElementId).ThenBy(n => n.Id, StringComparer.Ordinal))
        {
            if (_onward.ContainsKey(start.Id)) continue;
            Roots.Add(start.Id);
            _onward[start.Id] = [];
            var queue = new Queue<string>([start.Id]);
            while (queue.TryDequeue(out var id))
            {
                order.Add(id);
                foreach (var edge in _edges[id].OrderBy(e => _nodes[Far(e, id)].ElementId).ThenBy(e => Far(e, id), StringComparer.Ordinal))
                {
                    var next = Far(edge, id);
                    if (!_onward.TryAdd(next, [])) continue;
                    _onward[id].Add(edge);
                    _arrival[next] = edge;
                    queue.Enqueue(next);
                }
            }
        }

        foreach (var id in Enumerable.Reverse(order))
            _size[id] = 1 + Children(id).Sum(c => _size[c]);
        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in order)
        {
            _straight[id] = FindStraight(id);
            foreach (var child in Children(id))
            {
                var isNested = child != _straight[id] || levelOf is not null && levelOf[child] != levelOf[id];
                depth[child] = depth.GetValueOrDefault(id) + (isNested ? 1 : 0);
                if (depth[child] > MaxDepth) Detach(id, child);
            }
        }

        void Detach(string id, string child)
        {
            _onward[id].Remove(_arrival[child]);
            _arrival.Remove(child);
            if (_straight[id] == child) _straight[id] = null;
            depth[child] = 0;
            Roots.Add(child);
        }
    }

    public List<string> Children(string id) => _onward[id].Select(e => Far(e, id)).ToList();

    /// <summary>Whether the model does not say what goes straight on here, so that <see cref="Straight"/> is only likely.</summary>
    public bool IsGuess(string id) => _guessed.Contains(id);

    /// <summary>Whether another node leads here; false for a root.</summary>
    public bool Arrives(string id) => _arrival.ContainsKey(id);

    /// <summary>How many nodes are reached through this one, itself included.</summary>
    public int Size(string id) => _size[id];

    /// <summary>The node straight on from this one, or null where the pipe or duct ends or splits in two branches.</summary>
    public string? Straight(string id) => _straight[id];

    /// <summary>
    /// Everything that turns off here, with the side it is on in plan looking along the duct:
    /// 1 left, -1 right, 0 when plan does not say.
    /// </summary>
    public IEnumerable<(string Child, int Side)> Branches(string id)
    {
        foreach (var edge in _onward[id])
        {
            if (Far(edge, id) != _straight[id])
                yield return (Far(edge, id), SideOf(id, edge));
        }
    }

    // ---------------------------------------------------------------- straight or branch

    private string? FindStraight(string id)
    {
        var onward = _onward[id];
        if (onward.Count == 0) return null;

        var node = _nodes[id];
        if (node.Kind != NodeKind.Junction && onward.Count == 1) return Far(onward[0], id);

        var arrival = _arrival.GetValueOrDefault(id);
        if (TapOf(node) is not null)
        {
            // Fed through its own tap: the duct splits both ways and neither goes straight on.
            if (arrival is not null && IsTap(node, arrival)) return null;
            var through = onward.Where(e => !IsTap(node, e)).ToList();
            return through.Count == 0 ? null : Far(through.OrderBy(e => !IsSameDuct(node, e)).First(), id);
        }

        if (arrival is not null && EndAt(arrival, id)?.WorldNormal is { } back
            && onward.All(e => EndAt(e, id)?.WorldNormal is not null))
        {
            var edge = onward.MinBy(e => Dot(EndAt(e, id)!.WorldNormal!.Value, back))!;
            if (IsStraight(EndAt(edge, id)!.WorldNormal!.Value, back)) return Far(edge, id);
            if (node.Kind == NodeKind.Junction) return null;
        }

        // Nothing recorded: it goes on to where most of the system is, never to a terminal.
        _guessed.Add(id);
        return onward.Select(e => Far(e, id))
            .OrderBy(c => _nodes[c].ElementId != node.ElementId)
            .ThenBy(c => _nodes[c].Kind == NodeKind.Terminal)
            .ThenByDescending(c => _size[c])
            .ThenBy(c => _nodes[c].ElementId)
            .ThenBy(c => c, StringComparer.Ordinal)
            .First();
    }

    /// <summary>Whether two junctions are cut into the same duct.</summary>
    private bool IsSameDuct(SysNode node, SysEdge edge) => _nodes[Far(edge, node.Id)].ElementId == node.ElementId;

    private bool IsTap(SysNode node, SysEdge edge) => JunctionRun.IsTap(node, edge, _nodes[Far(edge, node.Id)]);

    // ---------------------------------------------------------------- left or right

    private int SideOf(string id, SysEdge branch)
    {
        if (!_arrival.TryGetValue(id, out var arrival)
            || Leaving(id, arrival) is not { } back || Leaving(id, branch) is not { } turn) return 0;

        var cross = back.Y * turn.X - back.X * turn.Y;
        var length = Math.Sqrt((back.X * back.X + back.Y * back.Y) * (turn.X * turn.X + turn.Y * turn.Y));
        // Too close to straight or to vertical to call it a side.
        return length < 0.05 || Math.Abs(cross) < 0.2 * length ? 0 : Math.Sign(cross);
    }

    /// <summary>The direction in the building in which a line leaves a node.</summary>
    private Vector3? Leaving(string id, SysEdge edge)
    {
        var node = _nodes[id];
        var end = EndAt(edge, id);
        if (TapOf(node) is null) return end?.WorldNormal;
        if (IsSameDuct(node, edge))
            return end?.WorldOrigin is { } from && EndAt(edge, Far(edge, id))?.WorldOrigin is { } to ? Minus(to, from) : null;
        return IsTap(node, edge) ? AwayFromTap(id, edge) : end?.WorldNormal;
    }

    /// <summary>
    /// A tap's own direction is that of the duct, so follow what is connected to it until it is
    /// clearly beside the duct.
    /// </summary>
    private Vector3? AwayFromTap(string id, SysEdge edge)
    {
        const double beside = 0.25;
        if (EndAt(edge, id) is not { WorldOrigin: { } origin, WorldNormal: { } axis }) return null;
        for (var steps = 0; steps < 50; steps++)
        {
            var next = Far(edge, id);
            foreach (var end in new[] { EndAt(edge, id), EndAt(edge, next) })
            {
                if (end?.WorldOrigin is not { } point) continue;
                var offset = Minus(point, origin);
                var along = Dot(offset, axis);
                offset = new Vector3(offset.X - along * axis.X, offset.Y - along * axis.Y, 0);
                if (Dot(offset, offset) > beside * beside) return offset;
            }

            if (_edges[next].Count != 2) return null;
            edge = _edges[next].First(e => !ReferenceEquals(e, edge));
            id = next;
        }

        return null;
    }

    private static Vector3 Minus(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}
