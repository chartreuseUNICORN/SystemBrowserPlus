using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Riser;

/// <summary>
/// One line of the drawing: everything between two branch points or pieces of equipment. The
/// valves, fittings and branch pumps on it are <see cref="Inner"/> nodes, in order from A to B.
/// </summary>
internal sealed class Conductor
{
    public required string A { get; init; }
    public required string B { get; init; }
    public required List<SysEdge> Edges { get; init; }
    public required List<string> Inner { get; init; }
    public required bool IsReturn { get; init; }
    /// <summary>Total pipe length, or null when any of it is unknown.</summary>
    public double? Length { get; init; }
    public string? Size { get; init; }

    public string Other(string id) => id == A ? B : A;
}

/// <summary>Supply or return pipework that is connected without passing through equipment.</summary>
internal sealed class Net
{
    public required bool IsReturn { get; init; }
    public List<Conductor> Conductors { get; } = [];
}

/// <summary>A hydronic loop: its supply and return pipework and the equipment on it.</summary>
internal sealed class Circuit
{
    public List<Net> Nets { get; } = [];
    public List<string> Sources { get; } = [];
    public List<string> Loads { get; } = [];
    /// <summary>The equipment that feeds this loop from another one, or null for a loop with its own plant.</summary>
    public string? Link { get; set; }
    public Circuit? Parent { get; set; }
    /// <summary>Position from the left: a loop is drawn to the right of the one that feeds it.</summary>
    public int Band { get; set; }

    /// <summary>
    /// Whether pipework leaves the plant on the right: supply does, and return comes back round to
    /// the left of it. Return that is drawn without its supply has the right side to itself.
    /// </summary>
    public bool IsOnRight(bool isReturn) => !isReturn || (Link is null && Nets.All(n => n.IsReturn));
}

/// <summary>Reduces a system graph to equipment, plant pumps, branch points and the lines between them.</summary>
internal sealed class RiserSkeleton
{
    private readonly Dictionary<string, SysNode> _nodes;
    private readonly Dictionary<string, List<Conductor>> _incident = new(StringComparer.Ordinal);

    public List<Conductor> Conductors { get; } = [];
    public List<Circuit> Circuits { get; } = [];

    /// <summary>Dead ends and the node each hangs off, outermost last.</summary>
    public List<(string Node, string Parent, SysEdge Edge)> Stubs { get; } = [];

    public RiserSkeleton(SystemGraph graph)
    {
        _nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var edges = graph.Edges
            .Where(e => e.SourceId != e.TargetId && _nodes.ContainsKey(e.SourceId) && _nodes.ContainsKey(e.TargetId))
            .ToList();
        PruneStubs(edges);

        var branchPumps = new HashSet<string>(StringComparer.Ordinal);
        BuildConductors(edges, branchPumps);
        BuildCircuits();
        foreach (var pump in _nodes.Values.Where(n => n.Role == NodeRole.Pump).OrderBy(n => n.ElementId))
        {
            if (ServesOnlySomeLoads(pump.Id) || ServesOnlySomeSources(pump.Id)) branchPumps.Add(pump.Id);
        }

        if (branchPumps.Count == 0) return;
        BuildConductors(edges, branchPumps);
        BuildCircuits();
    }

    public SysNode Node(string id) => _nodes[id];
    public bool IsPump(string id) => _nodes[id].Role == NodeRole.Pump;

    /// <summary>Whether two lines run straight through a tee, as far as the model says.</summary>
    public bool IsRun(string at, SysEdge a, SysEdge b) =>
        JunctionRun.Joins(_nodes[at], a, _nodes[Far(a, at)], b, _nodes[Far(b, at)]);

    /// <summary>The same for the two lines that arrive at and leave a tee.</summary>
    public bool IsRun(string at, Conductor a, Conductor b) => IsRun(at, EdgeAt(a, at), EdgeAt(b, at));

    private static SysEdge EdgeAt(Conductor c, string id) => c.A == id ? c.Edges[0] : c.Edges[^1];

    /// <summary>Equipment ends a line; everything else lets the water through.</summary>
    public bool IsEquipment(string id) =>
        !IsPump(id) && (_nodes[id].Role != NodeRole.None || _nodes[id].Kind is NodeKind.Equipment or NodeKind.Terminal);

    /// <summary>
    /// Whether water runs from A to B on a line, from what it connects: supply runs away from the
    /// sources of its loop, return towards them. Null when both ends lead to the same places.
    /// </summary>
    public bool? RunsForward(Conductor line)
    {
        if (Circuits.FirstOrDefault(c => c.Nets.Any(n => n.Conductors.Contains(line))) is not { } circuit) return null;
        var own = circuit.Nets.Where(n => n.IsReturn == line.IsReturn).SelectMany(n => n.Conductors).ToHashSet();
        own.Remove(line);
        // A loop is drawn from one link only, but exchangers side by side all feed it.
        var parent = circuit.Parent?.Nets.SelectMany(n => n.Conductors).ToHashSet() ?? [];
        bool IsSource(string id) => circuit.Sources.Contains(id)
            || (_nodes[id].Role == NodeRole.HeatTransfer && At(id).Any(parent.Contains));
        // Pumps in parallel are a way round each other, so the second time no pump is passed.
        return (Leads(true) ?? Leads(false)) is { } fromSource ? fromSource != line.IsReturn : null;

        // Whether the sources are at end A.
        bool? Leads(bool passPumps)
        {
            var (a, b) = (Reach(line.A, passPumps), Reach(line.B, passPumps));
            if (a.HasSource != b.HasSource) return a.HasSource;
            return a.HasSource && a.HasLoad != b.HasLoad ? b.HasLoad : null;
        }

        (bool HasSource, bool HasLoad) Reach(string start, bool passPumps)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { start };
            var queue = new Queue<string>([start]);
            var (hasSource, hasLoad) = (false, false);
            while (queue.TryDequeue(out var id))
            {
                var isSource = IsSource(id);
                hasSource |= isSource;
                // Equipment with one line only is where the water goes; a tank in between has two.
                hasLoad |= !isSource && IsEquipment(id) && At(id).Count(c => c == line || own.Contains(c)) == 1;
                if (IsPump(id) && !passPumps && id != start) continue;
                foreach (var next in At(id).Where(own.Contains))
                    if (seen.Add(next.Other(id))) queue.Enqueue(next.Other(id));
            }

            return (hasSource, hasLoad);
        }
    }

    public IReadOnlyList<Conductor> At(string id) => _incident.GetValueOrDefault(id) ?? [];

    private void PruneStubs(List<SysEdge> edges)
    {
        while (true)
        {
            var degree = Degrees(edges);
            var dead = edges.FindIndex(e => IsDead(e.SourceId) || IsDead(e.TargetId));
            if (dead < 0) break;
            var edge = edges[dead];
            var stub = IsDead(edge.TargetId) ? edge.TargetId : edge.SourceId;
            Stubs.Add((stub, stub == edge.TargetId ? edge.SourceId : edge.TargetId, edge));
            edges.RemoveAt(dead);

            bool IsDead(string id) => degree[id] == 1 && !IsEquipment(id) && !IsPump(id);
        }

        // Pruning works inwards from the ends, so a parent is placed before what hangs off it.
        Stubs.Reverse();
    }

    private static Dictionary<string, int> Degrees(List<SysEdge> edges)
    {
        var degree = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in edges.SelectMany(e => new[] { e.SourceId, e.TargetId }))
            degree[id] = degree.GetValueOrDefault(id) + 1;
        return degree;
    }

    private void BuildConductors(List<SysEdge> edges, HashSet<string> branchPumps)
    {
        Conductors.Clear();
        _incident.Clear();
        var at = new Dictionary<string, List<SysEdge>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            foreach (var id in new[] { edge.SourceId, edge.TargetId })
            {
                if (!at.TryGetValue(id, out var list)) at[id] = list = [];
                list.Add(edge);
            }
        }

        bool PassesThrough(string id) =>
            at[id].Count == 2 && !IsEquipment(id) && (!IsPump(id) || branchPumps.Contains(id));

        var used = new HashSet<SysEdge>(ReferenceEqualityComparer.Instance);
        // A ring with no equipment or branch point on it has no natural start, so it gets one.
        foreach (var start in at.Keys.Where(id => !PassesThrough(id)).Concat(at.Keys))
        {
            foreach (var first in at[start])
            {
                if (!used.Add(first)) continue;
                var chain = new List<SysEdge> { first };
                var inner = new List<string>();
                var current = Far(first, start);
                while (PassesThrough(current) && current != start)
                {
                    var next = at[current].First(e => !ReferenceEquals(e, chain[^1]));
                    if (!used.Add(next)) break;
                    inner.Add(current);
                    chain.Add(next);
                    current = Far(next, current);
                }

                Add(start, current, chain, inner);
            }
        }
    }

    private static string Far(SysEdge edge, string id) => edge.SourceId == id ? edge.TargetId : edge.SourceId;

    private void Add(string a, string b, List<SysEdge> edges, List<string> inner)
    {
        var pieces = Pieces(a, edges, inner).ToList();
        double? length = 0;
        foreach (var piece in pieces.Where(p => p.Kind == NodeKind.Segment))
            length += PipeData.Number(piece.Metadata, PipeData.Length);
        if (length is 0) length = null;

        var conductor = new Conductor
        {
            A = a, B = b, Edges = edges, Inner = inner, Length = length,
            IsReturn = edges.Select(e => PipeData.Text(e.Metadata, PipeData.Side)).FirstOrDefault(s => s is not null) == PipeData.Return,
            Size = pieces.Select(p => PipeData.Text(p.Metadata, PipeData.Size))
                .Where(s => s is not null).GroupBy(s => s).MaxBy(g => g.Count())?.Key,
        };
        Conductors.Add(conductor);
        foreach (var id in a == b ? new[] { a } : [a, b])
        {
            if (!_incident.TryGetValue(id, out var list)) _incident[id] = list = [];
            list.Add(conductor);
        }
    }

    private readonly record struct Piece(NodeKind Kind, IReadOnlyDictionary<string, object?> Metadata);

    /// <summary>Every real element along a line, folded or not, in order from <paramref name="start"/>.</summary>
    private IEnumerable<Piece> Pieces(string start, List<SysEdge> edges, List<string> inner)
    {
        var from = start;
        for (var i = 0; i < edges.Count; i++)
        {
            // Part of a pipe with branches cut into it: it has no node, and lies at the junction.
            var atJunction = edges[i].Metadata.ContainsKey(PipeData.Length)
                ? new Piece(NodeKind.Segment, edges[i].Metadata)
                : (Piece?)null;
            var isFirst = _nodes[from].Kind == NodeKind.Junction;
            if (isFirst && atJunction is { } first) yield return first;

            var folded = edges[i].InlineComponents.OrderBy(c => c.T);
            foreach (var c in edges[i].SourceId == from ? folded : folded.Reverse())
                yield return new Piece(c.Kind, c.Metadata);
            if (!isFirst && atJunction is { } last) yield return last;
            if (i < inner.Count)
            {
                yield return new Piece(_nodes[inner[i]].Kind, _nodes[inner[i]].Metadata);
                from = inner[i];
            }
        }
    }

    /// <summary>
    /// Height of the vertical run by which a line reaches the equipment at one end: positive when
    /// the pipe comes from above, negative from below, zero when it arrives level.
    /// </summary>
    public double DropAt(Conductor conductor, string equipment)
    {
        const double shortOffset = 1;
        var pieces = Pieces(conductor.A, conductor.Edges, conductor.Inner).ToList();
        if (conductor.A != equipment) pieces.Reverse();

        double height = 0;
        double? pipeZ = null;
        foreach (var piece in pieces)
        {
            if (PipeData.Number(piece.Metadata, PipeData.Length) is not { } length) continue;
            var rise = PipeData.Number(piece.Metadata, PipeData.Rise) ?? 0;
            if (rise > 0.9 * length)
            {
                height += rise;
                pipeZ = PipeData.Number(piece.Metadata, PipeData.Z) ?? pipeZ;
            }
            else if (length > shortOffset) break;
        }

        return pipeZ is { } z && PipeData.Number(_nodes[equipment].Metadata, PipeData.Z) is { } at && z < at
            ? -height
            : height;
    }

    /// <summary>
    /// A pump that some loads depend on and others do not belongs to a branch, and is drawn on
    /// that branch; the rest are plant pumps and get their own column.
    /// </summary>
    private bool ServesOnlySomeLoads(string pump)
    {
        if (At(pump).Count != 2) return false;
        var sources = _nodes.Values.Where(n => n.Role == NodeRole.HeatTransfer).Select(n => n.Id).ToList();
        if (sources.Count == 0) return false;

        // One side at a time: going through a load into the return pipework would find a way round.
        var isReturn = At(pump)[0].IsReturn;
        var before = LoadsReached(sources, isReturn, null);
        var after = LoadsReached(sources, isReturn, pump);
        return after.Count > 0 && after.Count < before.Count;
    }

    /// <summary>
    /// A pump between some sources of a plant and the pipework that joins them to the others, such
    /// as the circulator of one boiler, belongs to those sources and is drawn on their line.
    /// </summary>
    private bool ServesOnlySomeSources(string pump)
    {
        if (At(pump) is not { Count: 2 } lines) return false;
        var sources = Circuits.Where(c => c.Link is null && c.Nets.Any(n => n.Conductors.Contains(lines[0])))
            .SelectMany(c => c.Sources).ToHashSet(StringComparer.Ordinal);
        if (sources.Count < 2) return false;

        var sides = lines.Select(line => EquipmentReached(line, pump)).ToList();
        return sides.Any(own => own.Count > 0 && own.Count < sources.Count && own.IsSubsetOf(sources));
    }

    /// <summary>Equipment on the pipework at the far end of a line, without passing the pump it starts from.</summary>
    private HashSet<string> EquipmentReached(Conductor line, string pump)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { pump, line.Other(pump) };
        var queue = new Queue<string>([line.Other(pump)]);
        while (queue.TryDequeue(out var id))
        {
            if (IsEquipment(id)) continue;
            foreach (var next in At(id).Where(c => c.IsReturn == line.IsReturn).Select(c => c.Other(id)))
                if (seen.Add(next)) queue.Enqueue(next);
        }

        return seen.Where(IsEquipment).ToHashSet(StringComparer.Ordinal);
    }

    private HashSet<string> LoadsReached(List<string> sources, bool isReturn, string? without)
    {
        var reached = new HashSet<string>(sources, StringComparer.Ordinal);
        var queue = new Queue<string>(sources);
        while (queue.TryDequeue(out var id))
        {
            foreach (var conductor in At(id).Where(c => c.IsReturn == isReturn))
            {
                var next = conductor.Other(id);
                if (next != without && reached.Add(next) && !IsEquipment(next)) queue.Enqueue(next);
            }
        }

        return reached.Where(IsEquipment).Except(sources).ToHashSet(StringComparer.Ordinal);
    }

    private void BuildCircuits()
    {
        Circuits.Clear();
        var nets = new List<Net>();
        var netOf = new Dictionary<Conductor, Net>();
        foreach (var seed in Conductors)
        {
            if (netOf.ContainsKey(seed)) continue;
            var net = new Net { IsReturn = seed.IsReturn };
            nets.Add(net);
            var stack = new Stack<Conductor>([seed]);
            netOf[seed] = net;
            while (stack.TryPop(out var conductor))
            {
                net.Conductors.Add(conductor);
                foreach (var next in new[] { conductor.A, conductor.B }.Where(id => !IsEquipment(id)).SelectMany(At))
                {
                    if (next.IsReturn == seed.IsReturn && netOf.TryAdd(next, net)) stack.Push(next);
                }
            }
        }

        // Nets belong to one loop when equipment passes water from one to the other, or when a
        // bypass joins them. Equipment on more than two nets has several coils and proves nothing.
        var group = nets.ToDictionary(n => n, n => n);
        Net Find(Net n) => group[n] == n ? n : group[n] = Find(group[n]);
        foreach (var id in _incident.Keys)
        {
            var touching = At(id).Select(c => netOf[c]).Distinct().ToList();
            if (touching.Count == 2 || !IsEquipment(id))
            {
                foreach (var net in touching) group[Find(net)] = Find(touching[0]);
            }
        }

        var byGroup = new Dictionary<Net, Circuit>();
        foreach (var net in nets)
        {
            if (!byGroup.TryGetValue(Find(net), out var circuit))
                Circuits.Add(byGroup[Find(net)] = circuit = new Circuit());
            circuit.Nets.Add(net);
        }

        var circuitsAt = _incident.Keys.Where(IsEquipment).ToDictionary(
            id => id, id => At(id).Select(c => byGroup[Find(netOf[c])]).Distinct().ToList(), StringComparer.Ordinal);
        OrderCircuits(circuitsAt);
    }

    private void OrderCircuits(Dictionary<string, List<Circuit>> circuitsAt)
    {
        bool IsOwnSource(string id) => _nodes[id].Role == NodeRole.HeatTransfer && circuitsAt[id].Count == 1;
        int Size(Circuit c) => c.Nets.Sum(n => n.Conductors.Count);

        var equipment = circuitsAt.Keys.OrderBy(id => _nodes[id].ElementId).ToList();
        var ordered = new List<Circuit>();
        var roots = Circuits
            .OrderByDescending(c => equipment.Any(id => IsOwnSource(id) && circuitsAt[id][0] == c))
            .ThenByDescending(Size)
            .ToList();
        foreach (var root in roots)
        {
            if (ordered.Contains(root)) continue;
            ordered.Add(root);
            for (var i = ordered.Count - 1; i < ordered.Count; i++)
            {
                foreach (var link in equipment.Where(id => circuitsAt[id].Contains(ordered[i])))
                {
                    foreach (var child in circuitsAt[link].Where(c => !ordered.Contains(c)))
                    {
                        child.Parent = ordered[i];
                        child.Link = link;
                        ordered.Add(child);
                    }
                }
            }
        }

        foreach (var circuit in ordered)
        {
            foreach (var id in equipment.Where(id => circuitsAt[id].Contains(circuit)))
            {
                if (circuit.Link is { } link ? id == link : IsOwnSource(id)) circuit.Sources.Add(id);
                // Equipment on two loops is drawn once, in the loop that is drawn first.
                else if (ordered.First(c => circuitsAt[id].Contains(c)) == circuit) circuit.Loads.Add(id);
            }
        }

        Circuits.Clear();
        Circuits.AddRange(ordered);
    }
}
