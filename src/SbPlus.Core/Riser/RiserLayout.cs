using SbPlus.Core.Model;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Riser;

/// <summary>A point of the drawing while it is being laid out: Y runs DOWN, as on screen.</summary>
internal readonly record struct Pt(double X, double Y);

/// <summary>Space a node needs: its symbol, and the label under it.</summary>
internal readonly record struct Extent(double Width, double Height, double LabelWidth, double LabelHeight)
{
    /// <summary>How far an in-line symbol reaches from its pipe on its slimmer side, away from an actuator.</summary>
    public double Body { get; init; } = Height / 2;

    public double FullWidth => Math.Max(Width, LabelWidth);

    /// <summary>What the symbol covers from its centre, with room for its label below.</summary>
    public (Pt Min, Pt Max) Box => (new Pt(-Width / 2, -Height / 2), new Pt(Width / 2, Height / 2 + LabelHeight));
}

/// <summary>Chooses the connection point of each line of a component, given the side it comes from.</summary>
internal delegate Attachment[]? AttachLines(string id, IReadOnlyList<(SysEdge Line, Side From)> lines);

/// <summary>
/// Places a hydronic system as a riser diagram. The plant is at the bottom left; every load has a
/// row on its own level; supply and return risers climb side by side; a loop fed by another starts
/// at the equipment that feeds it and grows to the right. Headers and risers are trees drawn from
/// the order in which the model connects them, so a reverse return comes out as a third pipe and an
/// equal-length header as a symmetrical split, without either being looked for by name.
/// </summary>
internal sealed class RiserLayout
{
    internal const double Step = 26;
    private const double Reach = 72;
    private const double Overshoot = 26;
    /// <summary>Between supply and return of one unit: a pump on one has to clear the other.</summary>
    private const double PipeGap = 20;

    private readonly RiserSkeleton _skeleton;
    private readonly Func<string, Extent> _extent;
    private readonly RiserDiagram _diagram;
    private readonly AttachLines _attach;
    /// <summary>For each line, the tees on it that go on a bend, with the place of that bend in its route.</summary>
    private readonly Dictionary<Conductor, List<(int Tee, int Bend)>> _teeBends = [];
    /// <summary>How far the supply of a plant unit leaves from its centre line.</summary>
    private readonly Dictionary<string, double> _supplyOffset = new(StringComparer.Ordinal);

    private readonly Dictionary<string, (string Name, double Elevation)> _levels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _rowTop = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _drop = new(StringComparer.Ordinal);
    private readonly Dictionary<(Conductor, string), Port> _ports = [];
    private double _pitch;
    /// <summary>The tallest unit; units on a row share its centre line whatever their own height.</summary>
    private double _rowHeight;
    private double _plantTop;

    public Dictionary<string, Pt> Positions { get; } = new(StringComparer.Ordinal);
    public Dictionary<Conductor, List<Pt>> Routes { get; } = [];
    public HashSet<Conductor> Mains { get; } = [];
    public List<(string Name, double Y)> Floors { get; } = [];
    /// <summary>For lines led to connection points, how many points of the route come after its last bend before the equipment.</summary>
    public Dictionary<(Conductor Line, string Equipment), int> PointsAtEnd { get; } = [];

    /// <summary>How far the label of equipment moves down for lines that pass below its symbol.</summary>
    public Dictionary<string, double> LabelDrops { get; } = new(StringComparer.Ordinal);
    public double Right { get; private set; }
    public bool IsLoad(string id) => _drop.ContainsKey(id);

    /// <summary>Pumps on supply pipe that has its return close below, so a label under them would sit on it.</summary>
    public IEnumerable<string> PumpsAboveReturn => _skeleton.Circuits.Where(c => c.Link is not null)
        .SelectMany(c => c.Nets).Where(n => !n.IsReturn).SelectMany(n => n.Conductors)
        .SelectMany(c => new[] { c.A, c.B }).Where(_skeleton.IsPump).Distinct();

    /// <summary>Pumps on the line of one plant unit. The plant leaves room for a label under each.</summary>
    public IEnumerable<string> SourcePumps => _skeleton.Circuits.Where(c => c.Link is null).SelectMany(c => c.Sources)
        .SelectMany(_skeleton.At).SelectMany(c => c.Inner).Where(_skeleton.IsPump).Distinct();

    /// <summary>
    /// Where a line meets a component. <see cref="Line"/> is the height at which it runs towards
    /// the component; <see cref="At"/> differs from that when the last stretch is a vertical drop.
    /// </summary>
    private readonly record struct Port(Pt At, double Line);

    public RiserLayout(RiserSkeleton skeleton, RiserDiagram diagram, Func<string, Extent> extent, AttachLines attach)
    {
        _attach = attach;
        _skeleton = skeleton;
        _diagram = diagram;
        _extent = extent;
    }

    public void Run()
    {
        foreach (var circuit in _skeleton.Circuits)
            foreach (var id in circuit.Loads)
                _drop[id] = DropOf(id, circuit);

        AssignRows();
        _plantPitch = _skeleton.Conductors.SelectMany(c => new[] { c.A, c.B }).Distinct()
            .Where(id => _skeleton.IsPump(id) || _skeleton.Circuits.Any(c => c.Link is null && c.Sources.Contains(id)))
            .Concat(SourcePumps).Select(id => _extent(id)).Select(e => e.Height + e.LabelHeight + 18).Append(MinPlantPitch).Max();

        double x = 0;
        foreach (var band in _skeleton.Circuits.GroupBy(c => c.Band).OrderBy(g => g.Key))
        {
            var right = x;
            foreach (var circuit in band)
                right = Math.Max(right, PlaceCircuit(circuit, x));
            x = right;
        }

        Right = x;
        foreach (var conductor in _skeleton.Conductors.Where(c => !Routes.ContainsKey(c)))
            RouteDirect(conductor);
        ShapeTees();
        // Before the ways round equipment add bends of their own.
        var tees = Routes.ToDictionary(r => r.Key, r => TeesOnBends(r.Key, r.Value).Select(t => (t.Tee, At: r.Value[t.Bend])).ToList());
        LeadToPorts();
        foreach (var (line, route) in Routes)
            _teeBends[line] = tees[line].Select(t => (t.Tee, route.FindIndex(p => Math.Abs(p.X - t.At.X) + Math.Abs(p.Y - t.At.Y) < 0.01))).ToList();
        PlaceInnerNodes();
    }

    // ---------------------------------------------------------------- rows

    private double DropOf(string id, Circuit circuit)
    {
        var own = circuit.Nets.SelectMany(n => n.Conductors).Where(c => c.A == id || c.B == id).ToList();
        var drops = own.Select(c => _skeleton.DropAt(c, id)).Where(d => Math.Abs(d) > _diagram.MinDrop).ToList();
        // One pipe dropping and another arriving level still means the unit stands below the pipe.
        return drops.Count == 0 ? 0 : drops.MaxBy(Math.Abs);
    }

    private const string NoLevel = "";

    private void AssignRows()
    {
        var circuits = _skeleton.Circuits;
        foreach (var id in circuits.SelectMany(c => c.Loads))
            _levels[id] = PipeData.EquipmentFloor(_skeleton.Node(id)) ?? (NoLevel, double.MinValue);

        var levels = _levels.Values.Distinct()
            .OrderByDescending(l => l.Elevation).ThenBy(l => l.Name, StringComparer.Ordinal).ToList();
        var order = levels.Select((l, i) => (l, i)).ToDictionary(p => p.l, p => p.i);
        int LevelOf(string id) => order[_levels[id]];

        var row = new Dictionary<string, int>(StringComparer.Ordinal);
        var taken = new HashSet<(int Band, int Level, int Row)>();
        foreach (var circuit in circuits)
        {
            var span = circuit.Loads.Select(LevelOf).ToList();
            if (circuit.Link is { } link && row.ContainsKey(link)) span.Add(LevelOf(link));

            var earlier = circuits.TakeWhile(c => c != circuit).ToList();
            circuit.Band = circuit.Parent is { } parent
                ? parent.Band + 1
                : earlier.Count == 0 ? 0 : earlier.Max(c => c.Band) + 1;
            while (span.Count > 0 && earlier.Any(c => c.Band == circuit.Band && Overlaps(c, span)))
                circuit.Band++;

            // A line to a loop further right must not run into a unit of a loop it passes.
            if (circuit.Link is { } from && row.ContainsKey(from))
            {
                for (var band = circuit.Parent!.Band + 1; band < circuit.Band; band++)
                    taken.Add((band, LevelOf(from), row[from]));
            }

            var siblingLinks = circuits.Where(c => c != circuit && c.Parent == circuit.Parent && c.Link is not null)
                .Select(c => c.Link!).Where(row.ContainsKey).ToList();
            // The riser of a loop with its own plant comes from below, so it serves the lowest row first.
            var served = LoadOrder(circuit);
            if (circuit.Link is null) served.Reverse();
            foreach (var id in served)
            {
                var level = LevelOf(id);
                var candidate = circuit.Link is { } own && row.TryGetValue(own, out var start) && LevelOf(own) == level ? start : 0;
                while (taken.Contains((circuit.Band, level, candidate))
                       || (circuit.Parent is not null && siblingLinks.Any(l => l != circuit.Link && LevelOf(l) == level && row[l] == candidate)))
                    candidate++;
                row[id] = candidate;
                taken.Add((circuit.Band, level, candidate));
            }
        }

        bool Overlaps(Circuit other, List<int> span)
        {
            var theirs = other.Loads.Select(LevelOf).ToList();
            if (other.Link is { } link && row.ContainsKey(link)) theirs.Add(LevelOf(link));
            return theirs.Count > 0 && theirs.Min() <= span.Max() && span.Min() <= theirs.Max();
        }

        _rowHeight = row.Keys.Select(id => _extent(id).Height).DefaultIfEmpty(0).Max();

        // Every row is the same height, whatever the storey height is.
        _pitch = Math.Max(_rowHeight, 40) + row.Keys.Select(id => _extent(id).LabelHeight).DefaultIfEmpty(0).Max()
            + (_drop.Values.Any(d => d != 0) ? 3.5 * PipeGap : 2 * PipeGap);

        double y = 0;
        for (var level = 0; level < levels.Count; level++)
        {
            var onLevel = row.Where(r => LevelOf(r.Key) == level).ToList();
            foreach (var (id, index) in onLevel) _rowTop[id] = y + index * _pitch;
            y += (onLevel.Max(r => r.Value) + 1) * _pitch;
            if (levels[level].Name != NoLevel) Floors.Add((levels[level].Name, y));
        }

        _plantTop = y + 24;
    }

    /// <summary>Loads in the order the supply pipework reaches them: at a tee the branch before the run.</summary>
    private List<string> LoadOrder(Circuit circuit)
    {
        var starts = circuit.Sources.Count > 0 ? circuit.Sources : circuit.Loads.Take(1).ToList();
        var seen = new HashSet<string>(starts, StringComparer.Ordinal);
        var queue = new Queue<string>(starts);
        var arrival = new Dictionary<string, Conductor>(StringComparer.Ordinal);
        var result = new List<string>();
        var conductors = circuit.Nets.Where(n => !n.IsReturn).SelectMany(n => n.Conductors).ToHashSet();
        while (queue.TryDequeue(out var id))
        {
            foreach (var line in _skeleton.At(id).Where(conductors.Contains)
                         .OrderBy(c => arrival.TryGetValue(id, out var via) && _skeleton.IsRun(id, via, c)))
            {
                var next = line.Other(id);
                if (!seen.Add(next)) continue;
                arrival[next] = line;
                if (_skeleton.IsEquipment(next)) result.Add(next);
                else queue.Enqueue(next);
            }
        }

        var loads = circuit.Loads.ToHashSet(StringComparer.Ordinal);
        return result.Where(loads.Contains).Concat(circuit.Loads.Where(l => !result.Contains(l))).ToList();
    }

    // ---------------------------------------------------------------- circuits

    private double PlaceCircuit(Circuit circuit, double left)
    {
        var supply = circuit.Nets.Where(n => !n.IsReturn).ToList();
        var returns = circuit.Nets.Where(n => n.IsReturn).ToList();
        var x = left;
        double returnY;
        var startY = _plantTop;
        double pumpBottom = 0;

        var laidSupply = supply.Select(n => new NetPlan(this, n, circuit)).ToList();
        var laidReturn = returns.Select(n => new NetPlan(this, n, circuit)).ToList();

        if (circuit.Link is { } link && Positions.TryGetValue(link, out var linkAt))
        {
            var extent = _extent(link);
            var own = circuit.Nets.SelectMany(n => n.Conductors).Where(c => c.A == link || c.B == link)
                .OrderBy(c => c.IsReturn).ToList();
            var offsets = PortHeights(link, own.Select(c => (c, Side.Right)).ToList());
            for (var i = 0; i < own.Count; i++)
            {
                var y = linkAt.Y + (offsets?[i] ?? Spread(i, own.Count, extent.Height));
                _ports[(own[i], link)] = new Port(new Pt(linkAt.X + extent.Width / 2, y), y);
            }

            startY = own.Count > 0 ? _ports[(own[0], link)].Line : linkAt.Y;
            returnY = own.LastOrDefault(c => c.IsReturn) is { } back ? _ports[(back, link)].Line : linkAt.Y + PipeGap;
        }
        else
        {
            x = left + (returns.Count > 0 && !circuit.IsOnRight(true) ? 2 * Step : 0);
            var bottom = PlaceSources(circuit, ref x);
            pumpBottom = bottom;
            returnY = circuit.IsOnRight(true) ? startY : bottom + PipeGap;
        }

        var trunk = x + PipeGap;
        foreach (var plan in laidSupply)
        {
            plan.PlaceColumns(ref trunk, startY, ref pumpBottom);
        }

        var aroundPlant = circuit.Link is null && !circuit.IsOnRight(true);
        if (aroundPlant) returnY = Math.Max(returnY, pumpBottom + PipeGap);

        var returnTrunk = aroundPlant ? left + 2 * Step : trunk;
        foreach (var plan in laidReturn)
        {
            double unused = 0;
            plan.PlaceColumns(ref returnTrunk, returnY, ref unused);
        }

        // Risers first, because how many tracks they need decides where the loads can start.
        double loadsLeft = 0;
        PlaceLoads(circuit, 0);
        foreach (var plan in laidSupply) loadsLeft = Math.Max(loadsLeft, plan.PlaceRiser(ref trunk));
        returnTrunk = Math.Max(returnTrunk, trunk);
        foreach (var plan in laidReturn) loadsLeft = Math.Max(loadsLeft, plan.PlaceRiser(ref returnTrunk));

        var inner = circuit.Nets.SelectMany(n => n.Conductors)
            .Where(c => circuit.Loads.Contains(c.A) || circuit.Loads.Contains(c.B))
            .Select(InnerWidth).DefaultIfEmpty(0).Max();
        loadsLeft = Math.Max(loadsLeft, returnTrunk) + Math.Max(Reach, inner + 40);

        var right = PlaceLoads(circuit, loadsLeft);
        foreach (var plan in laidSupply.Concat(laidReturn)) plan.Commit();
        return right + PipeGap;
    }

    internal double InnerWidth(Conductor conductor) => conductor.Inner.Sum(id => _extent(id).Width + 14);

    /// <summary>The same with room for labels, which on the line of a plant unit are under the pumps.</summary>
    private double LabelledWidth(Conductor conductor) =>
        conductor.Inner.Sum(id => (_skeleton.IsPump(id) ? _extent(id).FullWidth : _extent(id).Width) + 14);

    private static double Spread(int index, int count, double height) =>
        count == 2 ? (index - 0.5) * Math.Min(PipeGap, height / 2) : height * ((index + 1.0) / (count + 1) - 0.5);

    /// <summary>Stacks the plant equipment; returns the bottom of the stack and moves x past it.</summary>
    private double PlaceSources(Circuit circuit, ref double x)
    {
        if (circuit.Sources.Count == 0) return _plantTop;

        var ordered = OrderPlant(circuit);
        var width = ordered.Max(id => _extent(id).FullWidth);
        var y = _plantTop;
        foreach (var id in ordered)
        {
            var extent = _extent(id);
            var at = new Pt(x + width / 2, y + extent.Height / 2);
            Positions[id] = at;
            var own = _skeleton.At(id).ToList();
            var offsets = PortHeights(id, own.Select(c => (c, circuit.IsOnRight(c.IsReturn) ? Side.Right : Side.Left)).ToList());
            if (offsets is not null) _supplyOffset[id] = own.Zip(offsets, (c, o) => (c, o)).FirstOrDefault(p => circuit.IsOnRight(p.c.IsReturn)).o;
            foreach (var side in own.GroupBy(c => c.IsReturn))
            {
                var lines = side.ToList();
                for (var i = 0; i < lines.Count; i++)
                {
                    var py = offsets is not null ? at.Y + offsets[own.IndexOf(lines[i])]
                        : lines.Count == 1 ? at.Y : at.Y + Spread(i, lines.Count, extent.Height);
                    _ports[(lines[i], id)] = new Port(new Pt(at.X + (circuit.IsOnRight(side.Key) ? 1 : -1) * extent.Width / 2, py), py);
                }
            }

            y += _plantPitch;
        }

        x += width;
        return y - 10;
    }

    private const double MinPlantPitch = 72;
    /// <summary>Shared by equipment and pumps, so a pump in line with a chiller needs no jog.</summary>
    private double _plantPitch;

    /// <summary>
    /// Plant equipment nearest the way out of its supply header goes on top, so the header is drawn
    /// running up to the riser. The order along the header is the model's.
    /// </summary>
    private List<string> OrderPlant(Circuit circuit)
    {
        var sources = circuit.Sources.ToHashSet(StringComparer.Ordinal);
        var net = circuit.Nets.FirstOrDefault(n => circuit.IsOnRight(n.IsReturn) && n.Conductors.Any(c => sources.Contains(c.A) || sources.Contains(c.B)));
        return net is null ? circuit.Sources : OrderAlongHeader(net, circuit.Sources, id => !sources.Contains(id));
    }

    /// <summary>
    /// Orders <paramref name="items"/> by walking their shared header from the end where it leaves
    /// for whatever satisfies <paramref name="isBeyond"/>.
    /// </summary>
    internal List<string> OrderAlongHeader(Net net, IReadOnlyCollection<string> items, Func<string, bool> isBeyond)
    {
        var conductors = net.Conductors.ToHashSet();
        var set = items.ToHashSet(StringComparer.Ordinal);
        bool IsEnd(string id) => _skeleton.IsEquipment(id) || _skeleton.IsPump(id);

        // Number of items still ahead when walking out from each junction decides which one is last.
        var exits = conductors
            .SelectMany(c => new[] { (End: c.A, Junction: c.B), (End: c.B, Junction: c.A) })
            .Where(p => IsEnd(p.End) && !set.Contains(p.End) && isBeyond(p.End) && !IsEnd(p.Junction))
            .OrderBy(p => _skeleton.Node(p.End).ElementId)
            .Select(p => (p.Junction, Way: _skeleton.At(p.Junction).First(c => conductors.Contains(c) && c.Other(p.Junction) == p.End)))
            .ToList();
        if (exits.Count == 0) return items.OrderBy(id => _skeleton.Node(id).ElementId).ToList();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Depth first, nearest equipment first, keeps the members of a sub-header together. Of two
        // units on one tee, the one on the run is the end of the header.
        void Visit(string id, Conductor way)
        {
            if (!seen.Add(id)) return;
            foreach (var next in _skeleton.At(id).Where(conductors.Contains)
                         .Select(c => (Id: c.Other(id), c.Length, Line: c))
                         .OrderBy(n => IsEnd(n.Id) ? 0 : 1).ThenBy(n => _skeleton.IsRun(id, way, n.Line)).ThenBy(n => n.Length ?? 0)
                         .ThenBy(n => _skeleton.Node(n.Id).ElementId))
            {
                if (set.Contains(next.Id))
                {
                    if (seen.Add(next.Id)) result.Add(next.Id);
                }
                else if (!IsEnd(next.Id)) Visit(next.Id, next.Line);
            }
        }

        foreach (var (junction, way) in exits) Visit(junction, way);
        result.AddRange(items.Where(i => !result.Contains(i)).OrderBy(id => _skeleton.Node(id).ElementId));
        return result;
    }

    /// <summary>Places the loads of a circuit with their left edges in line; returns the right edge.</summary>
    private double PlaceLoads(Circuit circuit, double left)
    {
        if (circuit.Loads.Count == 0) return left;
        var width = circuit.Loads.Max(id => _extent(id).FullWidth);
        foreach (var id in circuit.Loads)
        {
            var extent = _extent(id);
            var drop = _drop[id];
            var top = _rowTop[id];
            var x = left + width / 2;
            var y = drop > 0
                ? top + _pitch - extent.LabelHeight - 6 - extent.Height / 2
                : top + PipeGap / 2 + 6 + _rowHeight / 2;
            Positions[id] = new Pt(x, y);

            var lines = circuit.Nets.SelectMany(n => n.Conductors).Where(c => c.A == id || c.B == id)
                .OrderBy(c => c.IsReturn).ToList();
            var offsets = drop == 0 ? PortHeights(id, lines.Select(c => (c, Side.Left)).ToList()) : null;
            for (var i = 0; i < lines.Count; i++)
            {
                if (drop == 0)
                {
                    var py = y + (offsets?[i] ?? Spread(i, lines.Count, extent.Height));
                    _ports[(lines[i], id)] = new Port(new Pt(x - extent.Width / 2, py), py);
                    continue;
                }

                // Nested drops: the outer line goes to the far side, so the two never cross.
                var px = x - Spread(i, lines.Count, extent.Width);
                _ports[(lines[i], id)] = drop > 0
                    ? new Port(new Pt(px, y - extent.Height / 2), y - extent.Height / 2 - PipeGap * (lines.Count - i) - 4)
                    : new Port(new Pt(px, y + extent.Height / 2),
                        y + extent.Height / 2 + extent.LabelHeight + PipeGap * (i + 0.5));
            }
        }

        return left + width;
    }

    // ---------------------------------------------------------------- connection points

    /// <summary>
    /// Heights of the lines from the centre of the unit, when each has a connection point on the side
    /// it comes from and they keep their order; lines then run straight in. Otherwise null, and
    /// <see cref="LeadToPorts"/> leads them round.
    /// </summary>
    private double[]? PortHeights(string id, List<(Conductor Line, Side From)> lines)
    {
        const double apart = 6;
        if (_attach(id, lines.Select(l => (EdgeAt(l.Line, id), l.From)).ToList()) is not { } at) return null;
        foreach (var side in lines.Select((l, i) => (l.From, At: at[i])).GroupBy(p => p.From))
        {
            var heights = side.Select(p => p.At.Y).ToList();
            if (side.Any(p => p.At.Side != side.Key) || heights.Zip(heights.Skip(1), (a, b) => b - a).Any(d => d < apart)) return null;
        }

        return at.Select(a => a.Y).ToArray();
    }

    private static SysEdge EdgeAt(Conductor line, string id) => line.A == id ? line.Edges[0] : line.Edges[^1];

    /// <summary>Ends the lines of equipment on the connection points of its symbol.</summary>
    private void LeadToPorts()
    {
        foreach (var id in Positions.Keys.Where(_skeleton.IsEquipment).ToList())
        {
            var (center, extent) = (Positions[id], _extent(id));
            var own = Routes.Keys.Where(c => c.A != c.B && (c.A == id || c.B == id) && Routes[c].Count > 1)
                .Select(c => (Line: c, Route: c.A == id ? Enumerable.Reverse(Routes[c]).ToList() : Routes[c].ToList()))
                .Select(o => (o.Line, o.Route, From: SideOf(o.Route[^1], center, extent))).ToList();
            if (own.Count == 0 || own.Any(o => o.From is null)) continue;
            if (_attach(id, own.Select(o => (EdgeAt(o.Line, id), o.From!.Value)).ToList()) is not { } to) continue;

            foreach (var o in own) DropRepeats(o.Route);
            var paths = PortDetour.Find(center, extent.Width, extent.Height,
                own.Select((o, i) => new PortDetour.Line(o.Route[^2], o.Route[^1], o.From!.Value, to[i])).ToList());
            var foot = center.Y + extent.Height / 2;
            LabelDrops[id] = Math.Max(0, paths.SelectMany(p => p).Max(p => p.Y) - foot);
            for (var i = 0; i < own.Count; i++)
            {
                var route = own[i].Route;
                route.RemoveAt(route.Count - 1);
                var bends = route.Count;
                foreach (var point in paths[i]) Extend(route, point);
                PointsAtEnd[(own[i].Line, id)] = route.Count - bends;
                if (own[i].Line.A == id) route.Reverse();
                Routes[own[i].Line] = route;
            }
        }

        static Side? SideOf(Pt end, Pt center, Extent extent)
        {
            double x = end.X - center.X, y = end.Y - center.Y;
            if (Math.Abs(Math.Abs(x) - extent.Width / 2) < 0.5 && Math.Abs(y) <= extent.Height / 2) return x > 0 ? Side.Right : Side.Left;
            if (Math.Abs(Math.Abs(y) - extent.Height / 2) < 0.5 && Math.Abs(x) <= extent.Width / 2) return y > 0 ? Side.Bottom : Side.Top;
            return null;
        }

        static void DropRepeats(List<Pt> route)
        {
            for (var i = route.Count - 1; i > 0 && route.Count > 2; i--)
                if (Math.Abs(route[i].X - route[i - 1].X) + Math.Abs(route[i].Y - route[i - 1].Y) < 0.01) route.RemoveAt(i - 1);
        }

        // Points along a straight stretch would count as bends for the tees on the line.
        static void Extend(List<Pt> route, Pt point)
        {
            if (Math.Abs(route[^1].X - point.X) + Math.Abs(route[^1].Y - point.Y) < 0.01) return;
            if (route.Count > 1 && (Same(route[^2].X, route[^1].X, point.X) || Same(route[^2].Y, route[^1].Y, point.Y))) route[^1] = point;
            else route.Add(point);
        }

        static bool Same(double a, double b, double c) => Math.Abs(a - b) < 0.01 && Math.Abs(b - c) < 0.01;
    }

    // ---------------------------------------------------------------- everything else

    /// <summary>A bypass, or a line that closes a loop within a header: straight where possible.</summary>
    private void RouteDirect(Conductor conductor)
    {
        if (!TryEnd(conductor, conductor.A, out var a) || !TryEnd(conductor, conductor.B, out var b))
        {
            foreach (var id in new[] { conductor.A, conductor.B })
            {
                if (Positions.ContainsKey(id)) continue;
                Positions[id] = new Pt(Right + Step, _plantTop);
                Right += 2 * Step;
            }

            a = End(conductor, conductor.A);
            b = End(conductor, conductor.B);
        }

        if (Math.Abs(a.X - b.X) < 0.5 || Math.Abs(a.Y - b.Y) < 0.5)
            Routes[conductor] = [a, b];
        else if (conductor.A == conductor.B)
            Routes[conductor] = [a, new Pt(a.X + 8, a.Y - 8), a];
        else
        {
            var x = (a.X + b.X) / 2;
            Routes[conductor] = [a, new Pt(x, a.Y), new Pt(x, b.Y), b];
        }
    }

    private bool TryEnd(Conductor conductor, string id, out Pt at)
    {
        if (_ports.TryGetValue((conductor, id), out var port)) { at = port.At; return true; }
        return Positions.TryGetValue(id, out at);
    }

    private Pt End(Conductor conductor, string id) => TryEnd(conductor, id, out var at) ? at : default;

    /// <summary>Before valves and fittings take up room on the lines.</summary>
    private void ShapeTees()
    {
        var lines = Routes.Select(r => (Conductor: r.Key, Line: new TeeShape.Line(r.Key.A, r.Key.B, r.Key.Edges[0], r.Key.Edges[^1], r.Value))).ToList();
        TeeShape.Straighten(lines.Select(l => l.Line).ToList(), _skeleton, Positions, id => _extent(id).Box);
        foreach (var (conductor, line) in lines) Routes[conductor] = line.Route;
    }

    /// <summary>
    /// Valves and fittings that share a part of a line: the whole line, or what lies between the
    /// tees that go on its bends, given as the first and last point of the route.
    /// </summary>
    private sealed record Part(List<string> Ids, int First, int Last);

    private IEnumerable<Part> Parts(Conductor conductor, List<Pt> route)
    {
        var (node, point) = (0, 0);
        foreach (var (tee, bend) in _teeBends[conductor])
        {
            if (tee > node) yield return new Part(conductor.Inner.GetRange(node, tee - node), point, bend);
            (node, point) = (tee + 1, bend);
        }

        if (conductor.Inner.Count > node)
            yield return new Part(conductor.Inner.GetRange(node, conductor.Inner.Count - node), point, route.Count - 1);
    }

    /// <summary>A clear piece of a line, measured along it: X when it is level, else Y.</summary>
    private readonly record struct Stretch(bool IsLevel, double Line, double Low, double High, bool Forward)
    {
        public double Length => High - Low;
        public Pt At(double along) => IsLevel ? new Pt(along, Line) : new Pt(Line, along);
    }

    /// <summary>Space kept free beside a symbol on a line.</summary>
    private const double SymbolGap = 6;

    private static bool IsSquare(Pt a, Pt b) => (Math.Abs(a.X - b.X) < 0.01) != (Math.Abs(a.Y - b.Y) < 0.01);

    private double LongSide(string id) => _extent(id) is var e ? Math.Max(e.Width, e.Height) : 0;

    /// <summary>
    /// Spreads the valves and fittings of each line over a clear stretch of it: a level one when it
    /// has the room. When none has, the drawing is pulled apart there. A tee where the main runs on
    /// to a dead end goes on a bend, so that the dead end can be drawn in line with the main.
    /// </summary>
    private void PlaceInnerNodes()
    {
        foreach (var (conductor, route) in Routes)
            foreach (var (tee, bend) in _teeBends[conductor]) Positions[conductor.Inner[tee]] = route[bend];

        var columns = new List<(bool IsLevel, string Id)>();
        foreach (var conductor in Routes.Keys.ToList())
        {
            foreach (var part in Parts(conductor, Routes[conductor]).ToList())
            {
                var line = Routes[conductor];
                if (!Enumerable.Range(part.First + 1, part.Last - part.First).Any(i => IsSquare(line[i - 1], line[i])))
                {
                    // A line from a point back to itself: nothing to spread along.
                    foreach (var id in part.Ids) Positions[id] = line[part.First];
                    continue;
                }

                var sizes = part.Ids.Select(LongSide).ToList();
                var room = sizes.Sum() + (sizes.Count + 1) * SymbolGap;
                var place = StretchFor(conductor, part, sizes.Max(), room);
                if (place.Length < room)
                {
                    var missing = room - place.Length;
                    Widen(place, missing);
                    place = place with { High = place.High + missing };
                }

                var gap = (place.Length - sizes.Sum()) / (sizes.Count + 1);
                var along = place.Low + gap;
                if (sizes.Count == 1) along = InColumn(along + sizes[0] / 2, place, sizes[0], columns) - sizes[0] / 2;
                for (var i = 0; i < sizes.Count; i++)
                {
                    var next = place.Forward ? i : sizes.Count - 1 - i;
                    Positions[part.Ids[next]] = place.At(along + sizes[next] / 2);
                    along += sizes[next] + gap;
                }

                if (sizes.Count == 1) columns.Add((place.IsLevel, part.Ids[0]));
            }
        }
    }

    /// <summary>In line with a symbol on a neighbouring line when it is nearly so and there is room, like the pumps of two boilers.</summary>
    private double InColumn(double along, Stretch place, double size, List<(bool IsLevel, string Id)> columns) => columns
        .Where(c => c.IsLevel == place.IsLevel).Select(c => place.IsLevel ? Positions[c.Id].X : Positions[c.Id].Y)
        .Where(other => Math.Abs(other - along) < Step / 2 && other - size / 2 >= place.Low + SymbolGap && other + size / 2 <= place.High - SymbolGap)
        .OrderBy(other => Math.Abs(other - along)).Append(along).First();

    private Stretch StretchFor(Conductor conductor, Part part, double thickness, double room)
    {
        var route = Routes[conductor];
        return Enumerable.Range(part.First + 1, part.Last - part.First).Where(i => IsSquare(route[i - 1], route[i]))
            .SelectMany(i => ClearStretches(conductor, part, route, i, thickness))
            .OrderByDescending(s => s.IsLevel && s.Length >= room).ThenByDescending(s => s.Length >= room)
            .ThenByDescending(s => s.IsLevel).ThenByDescending(s => s.Length).First();
    }

    /// <summary>What other lines and symbols leave free of one stretch of a line; never empty.</summary>
    private List<Stretch> ClearStretches(Conductor conductor, Part part, List<Pt> route, int i, double thickness)
    {
        Pt a = route[i - 1], b = route[i];
        var level = Math.Abs(a.Y - b.Y) < 0.01;
        double Along(Pt p) => level ? p.X : p.Y;
        double Across(Pt p) => level ? p.Y : p.X;
        var line = Across(a);
        var body = part.Ids.Max(id => _extent(id).Body);
        double low = Math.Min(Along(a), Along(b)), high = Math.Max(Along(a), Along(b));

        var blocked = new List<(double Low, double High)>();
        foreach (var (id, at) in Positions)
        {
            if (part.Ids.Contains(id)) continue;
            var size = _extent(id);
            // Tees may still be turned, so they count as square.
            var isTee = !_skeleton.IsEquipment(id) && !_skeleton.IsPump(id);
            var half = (isTee ? LongSide(id) : level ? size.Width : size.Height) / 2;
            var halfAcross = (isTee ? LongSide(id) : level ? size.Height : size.Width) / 2;
            if (Math.Abs(Across(at) - line) < halfAcross + thickness / 2 + 1) blocked.Add((Along(at) - half, Along(at) + half));
        }

        foreach (var (other, points) in Routes)
        {
            for (var p = 1; p < points.Count; p++)
            {
                if (other == conductor && p == i) continue;
                double from = Math.Min(Across(points[p - 1]), Across(points[p])), to = Math.Max(Across(points[p - 1]), Across(points[p]));
                if (Math.Abs(Along(points[p - 1]) - Along(points[p])) < 0.01 && from < line + thickness / 2 && to > line - thickness / 2)
                    blocked.Add((Along(points[p]), Along(points[p])));
                // A line alongside may pass the actuator, which can face the other way, but not the body.
                // Moving along does not help against one that lies on this very line.
                else if (to - from < 0.01 && Math.Abs(from - line) > 0.01 && Math.Abs(from - line) < body + 1)
                    blocked.Add((Math.Min(Along(points[p - 1]), Along(points[p])), Math.Max(Along(points[p - 1]), Along(points[p]))));
            }
        }

        var result = new List<Stretch>();
        var start = low;
        foreach (var block in blocked.Where(o => o.High >= low && o.Low <= high).OrderBy(o => o.Low))
        {
            if (block.Low > start) result.Add(new Stretch(level, line, start, block.Low, Along(b) >= Along(a)));
            start = Math.Max(start, block.High);
        }

        if (high > start) result.Add(new Stretch(level, line, start, high, Along(b) >= Along(a)));
        if (result.Count == 0) result.Add(new Stretch(level, line, (low + high) / 2, (low + high) / 2, Along(b) >= Along(a)));
        return result;
    }

    /// <summary>
    /// Pulls the drawing apart in the middle of a stretch. Everything beyond moves by the same
    /// amount, so lines stay square, tees keep their shape and nothing new meets.
    /// </summary>
    private void Widen(Stretch place, double by)
    {
        var sideways = place.IsLevel;
        double Along(Pt p) => sideways ? p.X : p.Y;
        // Preferably not through a symbol elsewhere: the lines on its two sides would part from it.
        var boxes = Positions.Select(p => (At: Along(p.Value), Half: (sideways ? _extent(p.Key).Width : _extent(p.Key).Height) / 2)).ToList();
        var cut = new[] { 0.5, 0.25, 0.75, 0.02, 0.98 }.Select(t => place.Low + place.Length * t)
            .OrderBy(c => boxes.Count(s => Math.Abs(s.At - c) < s.Half)).First();

        Pt Move(Pt p) => Along(p) <= cut ? p : sideways ? p with { X = p.X + by } : p with { Y = p.Y + by };
        foreach (var id in Positions.Keys.ToList()) Positions[id] = Move(Positions[id]);
        foreach (var line in Routes.Keys.ToList()) Routes[line] = Routes[line].Select(Move).ToList();
        if (sideways) Right += by;
        else
        {
            for (var i = 0; i < Floors.Count; i++) Floors[i] = (Floors[i].Name, Move(new Pt(0, Floors[i].Y)).Y);
        }
    }

    /// <summary>
    /// The tees on a line whose main runs on to a dead end while the line turns off, each with the
    /// bend it goes on, in order: the first free bend when the branch comes before the tee, else the
    /// last. A line with too few bends leaves its remaining tees out; <see cref="TeeShape"/> sees to those.
    /// </summary>
    private List<(int Tee, int Bend)> TeesOnBends(Conductor conductor, List<Pt> route)
    {
        var before = new List<int>();
        var after = new List<int>();
        for (var i = 0; i < conductor.Inner.Count; i++)
        {
            var id = conductor.Inner[i];
            var ends = _skeleton.Stubs.Where(s => s.Parent == id).Select(s => s.Edge).ToList();
            if (ends.Any(e => _skeleton.IsRun(id, e, conductor.Edges[i + 1]))) before.Add(i);
            else if (ends.Any(e => _skeleton.IsRun(id, e, conductor.Edges[i]))) after.Add(i);
        }

        var bends = new SortedDictionary<int, int>();
        var next = 1;
        foreach (var tee in before)
        {
            if (next < route.Count - 1) bends[tee] = next++;
        }

        // Tees keep their order along the line, so each stays between its neighbours' bends.
        var limit = route.Count - 1;
        foreach (var tee in Enumerable.Reverse(after))
        {
            var highest = bends.Where(b => b.Key > tee).Select(b => b.Value).Append(limit).Min() - 1;
            if (highest > bends.Where(b => b.Key < tee).Select(b => b.Value).DefaultIfEmpty(0).Max()) bends[tee] = highest;
        }

        return bends.Select(b => (b.Key, b.Value)).ToList();
    }

    // ---------------------------------------------------------------- one net

    /// <summary>
    /// Supply or return pipework of a loop, cut by its plant pumps into stages. Each stage is a
    /// header joining what is upstream of it (sources, or the previous pumps) to what is downstream.
    /// Return pipework is walked from the source outwards too, against the flow.
    /// </summary>
    private sealed class NetPlan
    {
        private readonly RiserLayout _layout;
        private readonly RiserSkeleton _skeleton;
        private readonly Net _net;
        private readonly Circuit _circuit;
        private readonly HashSet<Conductor> _own;
        private readonly Dictionary<string, int> _stage = new(StringComparer.Ordinal);
        private readonly Dictionary<Conductor, List<Pt>> _routes = [];
        private readonly List<Action> _afterLoads = [];
        private readonly List<Header> _pending = [];

        /// <summary>A header waiting for its riser: its tree, near end and the point it leaves from.</summary>
        private sealed record Header(Tree Tree, List<string> Far, HashSet<Conductor> Conductors, string Start, Pt From, List<Conductor> Path);

        private sealed class Tree
        {
            public required HashSet<Conductor> Conductors { get; init; }
        }

        public NetPlan(RiserLayout layout, Net net, Circuit circuit)
        {
            _layout = layout;
            _skeleton = layout._skeleton;
            _net = net;
            _circuit = circuit;
            _own = net.Conductors.ToHashSet();
        }

        private bool IsEnd(string id) => _skeleton.IsEquipment(id) || _skeleton.IsPump(id);
        private IEnumerable<Conductor> At(string id) => _skeleton.At(id).Where(_own.Contains);

        private void ComputeStages(List<string> starts)
        {
            // 0-1 breadth first: passing a pump costs one stage, anything else is free.
            var queue = new LinkedList<string>(starts);
            foreach (var id in starts) _stage[id] = 0;
            while (queue.First is { } first)
            {
                queue.RemoveFirst();
                var id = first.Value;
                foreach (var next in At(id).Select(c => c.Other(id)))
                {
                    var cost = _skeleton.IsPump(next) ? 1 : 0;
                    var stage = _stage[id] + cost;
                    if (_stage.TryGetValue(next, out var known) && known <= stage) continue;
                    _stage[next] = stage;
                    if (_skeleton.IsEquipment(next)) continue;
                    if (cost == 0) queue.AddFirst(next);
                    else queue.AddLast(next);
                }
            }
        }

        public void PlaceColumns(ref double x, double y, ref double bottom)
        {
            var ids = _net.Conductors.SelectMany(c => new[] { c.A, c.B }).Distinct().ToList();
            var near = _circuit.Sources.Where(ids.Contains).ToList();
            if (near.Count == 0)
            {
                // No plant in the model: begin where the pipework is open, or at a pump.
                var start = ids.Where(id => !IsEnd(id)).OrderByDescending(id => _skeleton.Stubs.Any(s => s.Parent == id))
                    .Concat(ids.Where(_skeleton.IsPump)).FirstOrDefault();
                if (start is null) return;
                near = [start];
                _layout.Positions[start] = new Pt(x, y);
                x += Step;
            }

            ComputeStages(near);
            var last = _stage.Values.Max();
            for (var stage = 0; stage <= last; stage++)
            {
                var s = stage;
                // A line belongs to the header it leaves from: a pump's own stage counts downstream.
                var conductors = _net.Conductors.Where(c => StageOf(c) == s).ToHashSet();
                var far = conductors.SelectMany(c => new[] { c.A, c.B }).Distinct()
                    .Where(id => IsEnd(id) && !near.Contains(id) && !(_skeleton.IsPump(id) && _stage[id] <= s)).ToList();
                var pumps = far.Where(id => _skeleton.IsPump(id) && _stage[id] == s + 1).ToList();
                var loads = far.Except(pumps).ToList();

                foreach (var header in Split(conductors))
                {
                    var headerNear = near.Where(id => header.Any(c => c.A == id || c.B == id)).ToList();
                    if (headerNear.Count == 0) continue;
                    var headerPumps = pumps.Where(id => header.Any(c => c.A == id || c.B == id)).ToList();
                    var headerLoads = loads.Where(id => header.Any(c => c.A == id || c.B == id)).ToList();
                    PlaceHeader(header, headerNear, headerPumps, headerLoads, ref x, y, ref bottom);
                }

                near = pumps;
                if (near.Count == 0) break;
            }
        }

        private int StageOf(Conductor c)
        {
            int a = _stage.GetValueOrDefault(c.A, int.MaxValue), b = _stage.GetValueOrDefault(c.B, int.MaxValue);
            return Math.Min(a, b);
        }

        /// <summary>Connected pieces of a stage, with equipment and pumps as dead ends.</summary>
        private IEnumerable<HashSet<Conductor>> Split(HashSet<Conductor> conductors)
        {
            var left = conductors.ToHashSet();
            foreach (var seed in _net.Conductors.Where(conductors.Contains))
            {
                if (!left.Remove(seed)) continue;
                var part = new HashSet<Conductor> { seed };
                var stack = new Stack<Conductor>([seed]);
                while (stack.TryPop(out var c))
                {
                    foreach (var next in new[] { c.A, c.B }.Where(id => !IsEnd(id)).SelectMany(At))
                    {
                        if (!left.Remove(next)) continue;
                        part.Add(next);
                        stack.Push(next);
                    }
                }

                yield return part;
            }
        }

        private void PlaceHeader(
            HashSet<Conductor> conductors, List<string> near, List<string> pumps, List<string> loads,
            ref double x, double y, ref double bottom)
        {
            var tree = SpanningTree(conductors, near[0]);
            var nearSpan = Span(tree, near);
            var far = pumps.Count > 0 ? pumps : loads;
            if (far.Count == 0) return;
            var farSpan = Span(tree, far);

            // Where the near side ends and the far side begins, and the plain run between them.
            var path = PathBetween(tree, nearSpan, farSpan);
            var start = path.Start;
            var isSourceReturn = !_circuit.IsOnRight(_net.IsReturn) && _circuit.Link is null && near.Any(_circuit.Sources.Contains);

            Pt from;
            if (isSourceReturn)
            {
                // Return pipework meets the plant from the left and leaves underneath it.
                var min = near.Min(id => _layout.Positions[id].X - _layout._extent(id).FullWidth / 2);
                if (IsEnd(start)) from = PortOf(path.Conductors.FirstOrDefault() ?? tree.Conductors.First(), start).At;
                else
                {
                    // A pump or valve of one unit goes on the line between the header and that unit.
                    min -= near.SelectMany(At).Where(conductors.Contains).Select(_layout.LabelledWidth).DefaultIfEmpty(0).Max();
                    var draw = new Drawer(this, tree, near, path.Conductors, start, shared: nearSpan.Overlaps(farSpan) ? far : []);
                    draw.Place(start, min - PipeGap, null, Travel.None, null);
                    // Sub-headers grow towards the plant; make room for them.
                    if (draw.MaxX > min - PipeGap) draw.Shift(min - PipeGap - draw.MaxX);
                    from = _layout.Positions[start];
                }

                var foot = Math.Min(from.X, min - PipeGap) - (IsEnd(start) || SouthIsFree(tree, start, path.Conductors) ? 0 : Step / 1.5);
                _entry = [from, new Pt(foot, from.Y), new Pt(foot, y)];
                from = new Pt(foot, y);
            }
            else if (!IsEnd(start))
            {
                if (!_layout.Positions.ContainsKey(start))
                {
                    var draw = new Drawer(this, tree, near, path.Conductors, start, shared: []);
                    var width = near.Where(IsEnd).SelectMany(At).Where(conductors.Contains).Select(_layout.LabelledWidth).DefaultIfEmpty(0).Max();
                    x += width + PipeGap;
                    draw.Place(start, x, null, Travel.None, null);
                    // Sub-headers of the near side grow to the left; make room for them.
                    var overlap = x - draw.MinX;
                    if (overlap > 0)
                    {
                        x += overlap;
                        draw.Shift(overlap);
                    }
                }

                from = _layout.Positions[start];
                _entry = [from];
            }
            else
            {
                from = PortOf(path.Conductors.FirstOrDefault() ?? tree.Conductors.First(c => c.A == start || c.B == start), start).At;
                _entry = [from];
                x = Math.Max(x, from.X);
            }

            var entry = _entry;
            var interior = Math.Max(0, path.Nodes.Count - 1);
            if (pumps.Count > 0)
            {
                x = Math.Max(x, from.X) + Step + interior * Step + path.Conductors.Sum(_layout.InnerWidth);
                var ordered = _layout.OrderAlongHeader(new Net { IsReturn = _net.IsReturn }.With(NextStage(pumps)), pumps, id => !pumps.Contains(id));
                var pumpInner = conductors.Where(c => pumps.Contains(c.A) || pumps.Contains(c.B)).Select(_layout.InnerWidth).DefaultIfEmpty(0).Max();
                var tracks = pumps.Count > 1 ? Depth(tree, path.End, pumps) * Step : 0;
                var width = pumps.Max(id => _layout._extent(id).FullWidth);
                var center = x + tracks + pumpInner + width / 2 + 6;
                var rowY = y;
                foreach (var pump in ordered)
                {
                    var extent = _layout._extent(pump);
                    // The first pump is in line with the header, so a single pump makes no jog.
                    var py = pump == ordered[0] ? (loads.Count == 0 && _circuit.IsOnRight(_net.IsReturn) && _circuit.Link is null ? _layout.PlantLine(_circuit, y) : y) : rowY;
                    _layout.Positions[pump] = new Pt(center, py);
                    foreach (var c in At(pump))
                    {
                        var upstream = conductors.Contains(c);
                        _layout._ports[(c, pump)] = new Port(new Pt(center + (upstream ? -1 : 1) * extent.Width / 2, py), py);
                    }

                    rowY = py + _layout._plantPitch;
                    bottom = Math.Max(bottom, py + extent.Height / 2 + extent.LabelHeight + 6);
                }

                var trunk = x;
                var end = path.End;
                if (!IsEnd(end) && !_layout.Positions.ContainsKey(end))
                    new Drawer(this, tree, pumps, path.Conductors, end, shared: []).Place(end, trunk, null, Travel.Down, from.Y);
                Connect(path, entry, end, viaRow: true);
                foreach (var c in path.Conductors) _layout.Mains.Add(c);
                x = center + width / 2 + 6;

                if (loads.Count > 0)
                    PlaceRest(tree, loads);
                return;
            }

            if (path.Conductors.Count == 0)
            {
                // The loads hang directly off the plant header.
                PlaceRest(tree, loads);
                return;
            }

            _pending.Add(new Header(tree, loads, conductors, start, from, path.Conductors));
            _paths[_pending[^1]] = (path, entry);
            x = Math.Max(x, from.X);
            if (path.Nodes.Count > 1) x += interior * Step;
        }

        private List<Pt> _entry = [];
        private readonly Dictionary<Header, (Run Path, List<Pt> Entry)> _paths = [];

        private IEnumerable<Conductor> NextStage(List<string> pumps) =>
            _net.Conductors.Where(c => StageOf(c) == _stage[pumps[0]]);

        /// <summary>Loads fed from a header that also feeds pumps: they get a riser of their own.</summary>
        private void PlaceRest(Tree tree, List<string> loads)
        {
            var placed = tree.Conductors.SelectMany(c => new[] { c.A, c.B })
                .Where(id => !IsEnd(id) && _layout.Positions.ContainsKey(id)).ToList();
            var taken = new HashSet<(string, int)>();
            bool HeadsRight(string id) => _routes.Any(r =>
                (r.Key.A == id && r.Value.Count > 1 && r.Value[1].X > r.Value[0].X)
                || (r.Key.B == id && r.Value.Count > 1 && r.Value[^2].X > r.Value[^1].X));
            foreach (var junction in placed)
            {
                foreach (var branch in tree.Conductors.Where(c => (c.A == junction || c.B == junction) && !_routes.ContainsKey(c)).ToList())
                {
                    var next = branch.Other(junction);
                    if (_layout.Positions.ContainsKey(next) && !loads.Contains(next)) continue;
                    var reach = Beyond(tree, junction, branch);
                    var far = loads.Where(reach.Contains).ToList();
                    if (far.Count == 0) continue;
                    var from = _layout.Positions[junction];
                    var entry = new List<Pt> { from };
                    if (!taken.Add((junction, 0)) || HeadsRight(junction))
                    {
                        // The way right is taken, so leave above the header (or below it) first.
                        var rank = 1;
                        while (!taken.Add((junction, rank))) rank++;
                        entry.Add(new Pt(from.X, from.Y + (_net.IsReturn ? 1 : -1) * 14 * rank));
                    }

                    var header = new Header(tree, far, [], junction, from, [branch]);
                    _pending.Add(header);
                    _paths[header] = (new Run(junction, next, [next], [branch]), entry);
                }
            }
        }

        /// <summary>Draws the riser of each header that serves loads; returns its rightmost track.</summary>
        public double PlaceRiser(ref double x)
        {
            foreach (var header in _pending)
            {
                var (path, entry) = _paths[header];
                var interior = Math.Max(0, path.Nodes.Count - 1);
                x = Math.Max(x + Step, entry[^1].X + Step + interior * Step);
                if (!IsEnd(path.End))
                {
                    if (!_layout.Positions.ContainsKey(path.End))
                    {
                        var draw = new Drawer(this, header.Tree, header.Far, path.Conductors, path.End, shared: []);
                        draw.Place(path.End, x, null, Travel.Up, entry[^1].Y);
                        x = Math.Max(x, draw.MaxX);
                    }

                    Connect(path, entry, path.End, viaRow: false);
                }
                else
                {
                    var riser = x;
                    var last = path.Conductors[^1];
                    _afterLoads.Add(() =>
                    {
                        // Equipment of a loop that is drawn later is joined up directly at the end.
                        if (!_layout.Positions.ContainsKey(path.End)) return;
                        var port = PortOf(last, path.End);
                        ConnectPoints(path, entry, [new Pt(riser, entry[^1].Y), new Pt(riser, port.Line), new Pt(port.At.X, port.Line), port.At]);
                    });
                }

                foreach (var c in path.Conductors) _layout.Mains.Add(c);
            }

            return x;
        }

        public void Commit()
        {
            foreach (var action in _afterLoads) action();
            foreach (var (conductor, route) in _routes) _layout.Routes[conductor] = Clean(route);
        }

        private Port PortOf(Conductor conductor, string id) =>
            _layout._ports.TryGetValue((conductor, id), out var port)
                ? port
                : new Port(_layout.Positions[id], _layout.Positions[id].Y);

        private void Connect(Run path, List<Pt> entry, string end, bool viaRow)
        {
            var last = path.Conductors.LastOrDefault();
            if (last is null) return;
            var to = IsEnd(end) ? PortOf(last, end).At : _layout.Positions[end];
            var from = entry[^1];
            ConnectPoints(path, entry, viaRow && IsEnd(end)
                ? [new Pt((from.X + to.X) / 2, from.Y), new Pt((from.X + to.X) / 2, to.Y), to]
                : _detour.TryGetValue(end, out var detour)
                    ? [new Pt(detour[0].X, from.Y), .. detour, to]
                    : [new Pt(to.X, from.Y), to]);
        }

        /// <summary>
        /// Lays a run of lines over one route. The branch points between them (a bypass, say) are
        /// spread along its longest level stretch.
        /// </summary>
        private void ConnectPoints(Run path, List<Pt> entry, List<Pt> rest)
        {
            var route = Clean([.. entry, .. rest]);
            var count = path.Conductors.Count;
            if (count <= 1)
            {
                if (count == 1) _routes[path.Conductors[0]] = Oriented(path.Conductors[0], path.Start, route);
                return;
            }

            var best = 1;
            for (var i = 2; i < route.Count; i++)
                if (Level(i) > Level(best)) best = i;
            double Level(int i) => route[i].Y == route[i - 1].Y ? Math.Abs(route[i].X - route[i - 1].X) : -1;

            Pt a = route[best - 1], b = route[best];
            var stops = new List<Pt>();
            for (var i = 1; i < count; i++)
            {
                var at = new Pt(a.X + (b.X - a.X) * i / count, a.Y);
                // A bypass drops straight down when its other end is already placed above this run.
                foreach (var partner in Partners(path.Nodes[i - 1], path))
                {
                    if (partner > Math.Min(a.X, b.X) + 4 && partner < Math.Max(a.X, b.X) - 4
                        && stops.All(s => Math.Abs(s.X - partner) > 6))
                        at = at with { X = partner };
                }

                stops.Add(at);
                _layout.Positions[path.Nodes[i - 1]] = at;
            }

            var node = path.Start;
            for (var i = 0; i < count; i++)
            {
                List<Pt> piece = i == 0
                    ? [.. route.Take(best), stops[0]]
                    : i == count - 1 ? [stops[^1], .. route.Skip(best)] : [stops[i - 1], stops[i]];
                _routes[path.Conductors[i]] = Oriented(path.Conductors[i], node, piece);
                node = path.Conductors[i].Other(node);
            }
        }

        /// <summary>Where the lines of a branch point lead that are not on the run itself.</summary>
        private IEnumerable<double> Partners(string id, Run path) =>
            _skeleton.At(id).Except(path.Conductors).Where(c => !_own.Contains(c) || !_routes.ContainsKey(c)).Select(c => c.Other(id))
                .Where(other => !IsEnd(other) && _layout.Positions.ContainsKey(other))
                .Select(other => _layout.Positions[other].X);

        private static List<Pt> Oriented(Conductor c, string start, List<Pt> route) =>
            c.A == start ? route : Enumerable.Reverse(route).ToList();

        // ------------------------------------------------------------ trees

        private Tree SpanningTree(HashSet<Conductor> conductors, string root)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { root };
            var kept = new HashSet<Conductor>();
            var queue = new Queue<string>([root]);
            while (queue.TryDequeue(out var id))
            {
                if (IsEnd(id) && id != root) continue;
                foreach (var c in At(id).Where(conductors.Contains))
                {
                    if (!seen.Add(c.Other(id))) continue;
                    kept.Add(c);
                    queue.Enqueue(c.Other(id));
                }
            }

            return new Tree { Conductors = kept };
        }

        /// <summary>The junctions needed to join some ends together; the end itself when there is one.</summary>
        private HashSet<string> Span(Tree tree, List<string> ends)
        {
            var conductors = tree.Conductors.ToList();
            var keep = ends.ToHashSet(StringComparer.Ordinal);
            while (true)
            {
                var degree = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var id in conductors.SelectMany(c => new[] { c.A, c.B })) degree[id] = degree.GetValueOrDefault(id) + 1;
                var removed = conductors.RemoveAll(c =>
                    (degree[c.A] == 1 && !keep.Contains(c.A)) || (degree[c.B] == 1 && !keep.Contains(c.B)));
                if (removed == 0) break;
            }

            var span = conductors.SelectMany(c => new[] { c.A, c.B }).Where(id => !IsEnd(id)).ToHashSet(StringComparer.Ordinal);
            return span.Count > 0 ? span : [ends[0]];
        }

        /// <summary>Lines from <see cref="Start"/> to <see cref="End"/>; Nodes are the points after Start.</summary>
        private sealed record Run(string Start, string End, List<string> Nodes, List<Conductor> Conductors);

        private static Run PathBetween(Tree tree, HashSet<string> from, HashSet<string> to)
        {
            var shared = from.FirstOrDefault(to.Contains);
            if (shared is not null) return new Run(shared, shared, [], []);

            var parent = new Dictionary<string, Conductor?>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            foreach (var id in from.Order(StringComparer.Ordinal)) { parent[id] = null; queue.Enqueue(id); }
            while (queue.TryDequeue(out var id))
            {
                if (to.Contains(id))
                {
                    var nodes = new List<string>();
                    var lines = new List<Conductor>();
                    var at = id;
                    while (parent[at] is { } c)
                    {
                        nodes.Insert(0, at);
                        lines.Insert(0, c);
                        at = c.Other(at);
                    }

                    return new Run(at, id, nodes, lines);
                }

                foreach (var c in tree.Conductors.Where(c => c.A == id || c.B == id))
                {
                    if (parent.TryAdd(c.Other(id), c)) queue.Enqueue(c.Other(id));
                }
            }

            var only = from.First();
            return new Run(only, only, [], []);
        }

        private HashSet<string> Beyond(Tree tree, string from, Conductor first)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { from, first.Other(from) };
            var stack = new Stack<string>([first.Other(from)]);
            while (stack.TryPop(out var id))
            {
                if (IsEnd(id)) continue;
                foreach (var c in tree.Conductors.Where(c => c.A == id || c.B == id))
                    if (seen.Add(c.Other(id))) stack.Push(c.Other(id));
            }

            seen.Remove(from);
            return seen;
        }

        private int Depth(Tree tree, string root, List<string> ends)
        {
            if (IsEnd(root)) return 0;
            int Walk(string id, Conductor? via) => IsEnd(id) ? 0 : 1 + tree.Conductors
                .Where(c => c != via && (c.A == id || c.B == id)).Select(c => Walk(c.Other(id), c)).DefaultIfEmpty(0).Max();
            // Only equal splits step sideways, one track per halving.
            return (int)Math.Ceiling(Math.Log2(ends.Count + 1)) is var steps ? Math.Min(steps, Walk(root, null)) : 0;
        }

        private bool SouthIsFree(Tree tree, string start, List<Conductor> path)
        {
            var y = _layout.Positions[start].Y;
            return !tree.Conductors.Any(c => (c.A == start || c.B == start) && !path.Contains(c)
                && _routes.TryGetValue(c, out var route) && route.Any(p => p.Y > y + 1));
        }

        private readonly Dictionary<string, List<Pt>> _detour = new(StringComparer.Ordinal);

        private enum Travel { None, Up, Down, Across }

        // ------------------------------------------------------------ drawing a tree

        /// <summary>
        /// Draws a header or riser as a vertical trunk with level branches. A branch point sits at
        /// the height of the branch it feeds. When the pipework turns back past branches it has
        /// already served, it moves to a new track beside the old one.
        /// </summary>
        private sealed class Drawer
        {
            private readonly NetPlan _plan;
            private readonly Tree _tree;
            private readonly HashSet<string> _ends;
            private readonly HashSet<Conductor> _skip;
            private readonly List<(string Id, bool IsNode)> _placed = [];
            private readonly List<Conductor> _drawn = [];

            public double MinX { get; private set; } = double.MaxValue;
            public double MaxX { get; private set; } = double.MinValue;

            public Drawer(NetPlan plan, Tree tree, List<string> ends, List<Conductor> skip, string root, List<string> shared)
            {
                _plan = plan;
                _tree = tree;
                _ends = [.. ends, .. shared];
                _skip = [.. skip];
            }

            private sealed record Child(Conductor Line, string Id, List<double> Rows, bool IsLeaf)
            {
                public double Mid => (Rows.Min() + Rows.Max()) / 2;
            }

            /// <summary>
            /// The height a branch leads to: where its first branch point will be placed, which is
            /// not always on the same side as most of what it serves.
            /// </summary>
            private double Target(Child child, double near)
            {
                if (child.IsLeaf) return child.Rows[0];
                var children = Children(child.Id, child.Line);
                return IsSplit(child.Id, child.Line, children) ? Middle(children) : LevelRow(child.Id, child.Line, children, near).Y;
            }

            /// <summary>
            /// What is level with its tee: equipment first, nearest first; otherwise the smaller of the
            /// sub-branches. Of two units it is the one on the branch, as the run goes on along the header.
            /// </summary>
            private (Child Child, double Y) LevelRow(string id, Conductor? way, List<Child> children, double near)
            {
                var turning = way is null ? children : children.Where(c => !_plan._skeleton.IsRun(id, way, c.Line)).ToList();
                var level = (turning.Any(c => c.IsLeaf) ? turning : children).OrderBy(c => c.IsLeaf ? 0 : 1)
                    .ThenBy(c => c.IsLeaf ? 0 : c.Rows.Count)
                    .ThenBy(c => c.Rows.Min(r => Math.Abs(r - near))).First();
                return (level, level.Rows.MinBy(r => Math.Abs(r - near)));
            }

            private readonly List<(double X, double Low, double High)> _reserved = [];

            private void Reserve(double x, IEnumerable<double> heights)
            {
                var all = heights.ToList();
                _reserved.Add((x, all.Min(), all.Max()));
            }

            /// <summary>The nearest track beside x with nothing on it between these heights.</summary>
            private double Track(double x, int side, IEnumerable<double> heights)
            {
                var all = heights.ToList();
                double low = all.Min() - 2, high = all.Max() + 2;
                do x += side * Step;
                while (_reserved.Any(r => Math.Abs(r.X - x) < Step / 2 - 1 && r.Low < high && r.High > low));
                return x;
            }

            private List<Child> Children(string id, Conductor? via)
            {
                var result = new List<Child>();
                foreach (var line in _tree.Conductors.Where(c => c != via && !_skip.Contains(c) && (c.A == id || c.B == id)))
                {
                    var next = line.Other(id);
                    var rows = Rows(next, line);
                    if (rows.Count > 0) result.Add(new Child(line, next, rows, _plan.IsEnd(next)));
                }

                return result;
            }

            private List<double> Rows(string id, Conductor via)
            {
                if (_plan.IsEnd(id))
                    return _ends.Contains(id) && _plan._layout.Positions.ContainsKey(id) ? [_plan.PortOf(via, id).Line] : [];
                return _tree.Conductors.Where(c => c != via && (c.A == id || c.B == id))
                    .SelectMany(c => Rows(c.Other(id), c)).ToList();
            }

            public void Shift(double dx)
            {
                foreach (var (id, _) in _placed)
                    _plan._layout.Positions[id] = _plan._layout.Positions[id] with { X = _plan._layout.Positions[id].X + dx };
                foreach (var line in _drawn)
                {
                    var route = _plan._routes[line];
                    for (var i = 0; i < route.Count; i++)
                    {
                        // The end on equipment stays where it is.
                        var id = i == 0 ? line.A : i == route.Count - 1 ? line.B : null;
                        if (id is null || !_plan.IsEnd(id)) route[i] = route[i] with { X = route[i].X + dx };
                    }
                }

                MinX += dx;
                MaxX += dx;
            }

            /// <param name="arrivingFrom">Height of the point this branch point is reached from.</param>
            public void Place(string id, double x, Conductor? via, Travel travel, double? arrivingFrom, double? fixedY = null)
            {
                var children = Children(id, via);
                if (children.Count == 0)
                {
                    Put(id, new Pt(x, fixedY ?? arrivingFrom ?? 0));
                    return;
                }

                var near = arrivingFrom ?? children.Min(c => c.Rows.Min());
                var side = Direction(children, x);
                var rows = children.SelectMany(c => c.Rows).ToList();
                var way = via ?? _skip.FirstOrDefault(c => c.A == id || c.B == id);
                double y;
                Child? level = null;
                if (fixedY is { } given) y = given;
                else if (IsSplit(id, way, children))
                {
                    y = Middle(children);
                    if (travel is Travel.Up or Travel.Down)
                    {
                        // A symmetrical split is entered from the side, midway between its branches.
                        _plan._detour[id] = [new Pt(x, y)];
                        Reserve(x, [near, y]);
                        x = Track(x, side, rows);
                        travel = Travel.Across;
                    }
                }
                else
                {
                    (level, y) = LevelRow(id, way, children, near);
                }

                if (arrivingFrom is { } origin && travel is Travel.Up or Travel.Down)
                {
                    // The model may serve the far floors first; the trunk then arrives the other way.
                    travel = Math.Abs(y - origin) < 0.5 ? Travel.Across : y < origin ? Travel.Up : Travel.Down;
                }

                level ??= children.FirstOrDefault(c => c.IsLeaf && Math.Abs(c.Rows[0] - y) < 0.5);
                var others = children.Where(c => c != level).OrderBy(c => c.Rows.Count).ToList();
                var backwards = others.Any(c => travel == Travel.Up && Target(c, y) > y || travel == Travel.Down && Target(c, y) < y)
                    // With branches both ways the trunk can only be entered from the side it came from.
                    && !others.Any(c => travel == Travel.Up && Target(c, y) < y || travel == Travel.Down && Target(c, y) > y);
                if (backwards)
                {
                    var beyond = travel == Travel.Up ? y - Overshoot : y + Overshoot;
                    Reserve(x, [near, y, beyond]);
                    var track = Track(x, side, [.. rows, y, beyond]);
                    _plan._detour[id] = [new Pt(x, beyond), new Pt(track, beyond)];
                    x = track;
                    travel = travel == Travel.Up ? Travel.Down : Travel.Up;
                }

                Put(id, new Pt(x, y));
                Reserve(x, [.. rows, y, near]);

                bool upBusy = travel == Travel.Down, downBusy = travel == Travel.Up, asideBusy = false;
                if (level is not null) DrawAcross(id, level, x, y, side);

                foreach (var child in others)
                {
                    var up = Target(child, y) < y;
                    var busy = up ? upBusy : downBusy;
                    if (!busy)
                    {
                        if (up) upBusy = true; else downBusy = true;
                        DrawAlong(id, child, x, y, up);
                    }
                    else
                    {
                        // That way along the trunk is taken: leave on the free side and run beside it.
                        var aside = !asideBusy && travel != Travel.Across;
                        asideBusy = true;
                        var track = aside ? x - side * Step / 2 : Track(x, side, [.. child.Rows, y]);
                        Reserve(track, [.. child.Rows, y]);
                        DrawAside(id, child, x, y, track, up, aside);
                    }
                }
            }

            private int Direction(List<Child> children, double x)
            {
                var ends = children.SelectMany(c => Ends(c.Id, c.Line)).ToList();
                if (ends.Any(_plan._circuit.Loads.Contains)) return 1;
                return ends.Average(e => _plan._layout.Positions[e].X) >= x ? 1 : -1;
            }

            private IEnumerable<string> Ends(string id, Conductor via) => _plan.IsEnd(id)
                ? _ends.Contains(id) ? [id] : []
                : _tree.Conductors.Where(c => c != via && (c.A == id || c.B == id)).SelectMany(c => Ends(c.Other(id), c));

            /// <summary>Midway between two branches, but not on the row of a unit that stands between them.</summary>
            private double Middle(List<Child> children)
            {
                var y = children.Average(c => c.Mid);
                var isTaken = _plan._layout._rowTop.Keys.Any(id =>
                    _plan._layout.Positions.TryGetValue(id, out var at) && Math.Abs(at.Y - y) < 1.5 * PipeGap);
                return isTaken ? y + _plan._layout._pitch / 2 : y;
            }

            /// <summary>
            /// Whether a branch point is entered from the side, midway between its two branches: when
            /// they are the run of the tee, or, where the model does not say, when their lengths match.
            /// </summary>
            private bool IsSplit(string id, Conductor? way, List<Child> children)
            {
                if (children.Count != 2) return false;
                Child a = children[0], b = children[1];
                if (_plan._skeleton.IsRun(id, a.Line, b.Line)) return a.Rows.Max() < b.Rows.Min() || b.Rows.Max() < a.Rows.Min();
                return !(way is not null && children.Any(c => _plan._skeleton.IsRun(id, way, c.Line))) && IsEqualSplit(children);
            }

            /// <summary>Two branches of matching shape whose real pipe lengths agree within the tolerance.</summary>
            private bool IsEqualSplit(List<Child> children)
            {
                if (children.Count != 2 || children[0].Rows.Count != children[1].Rows.Count) return false;
                var a = Lengths(children[0].Id, children[0].Line);
                var b = Lengths(children[1].Id, children[1].Line);
                var all = a.Concat(b).ToList();
                if (all.Any(l => l is null or <= 0)) return false;
                // On a riser a tee between two floors is placed by the floors, not by lengths.
                var loads = children.SelectMany(c => Ends(c.Id, c.Line)).Where(_plan._layout.IsLoad).ToList();
                if (loads.Select(id => _plan._layout._levels[id]).Distinct().Count() > 1) return false;
                return all.Max()!.Value - all.Min()!.Value <= _plan._layout._diagram.EqualLengthTolerance * all.Max()!.Value;
            }

            private IEnumerable<double?> Lengths(string id, Conductor via) => _plan.IsEnd(id)
                ? _ends.Contains(id) ? [via.Length] : []
                : _tree.Conductors.Where(c => c != via && (c.A == id || c.B == id))
                    .SelectMany(c => Lengths(c.Other(id), c)).Select(l => l + via.Length);

            private void Put(string id, Pt at)
            {
                _plan._layout.Positions[id] = at;
                _placed.Add((id, true));
                MinX = Math.Min(MinX, at.X);
                MaxX = Math.Max(MaxX, at.X);
            }

            private void Draw(Conductor line, string from, List<Pt> route)
            {
                _plan._routes[line] = Oriented(line, from, route);
                _drawn.Add(line);
            }

            private void DrawLeaf(string from, Child child, Func<Port, List<Pt>> route)
            {
                if (_plan._circuit.Loads.Contains(child.Id))
                    // Loads only get their final column once every riser is known.
                    _plan._afterLoads.Add(() => Draw(child.Line, from, route(_plan.PortOf(child.Line, child.Id))));
                else
                    Draw(child.Line, from, route(_plan.PortOf(child.Line, child.Id)));
            }

            private void DrawAcross(string id, Child child, double x, double y, int side)
            {
                if (child.IsLeaf)
                {
                    DrawLeaf(id, child, port => [new Pt(x, y), new Pt(port.At.X, port.Line), port.At]);
                    return;
                }

                _plan._layout.Mains.Add(child.Line);
                Place(child.Id, Track(x, side, [.. child.Rows, y]), child.Line, Travel.Across, y, y);
                Draw(child.Line, id, [new Pt(x, y), _plan._layout.Positions[child.Id]]);
            }

            private void DrawAlong(string id, Child child, double x, double y, bool up)
            {
                if (child.IsLeaf)
                {
                    DrawLeaf(id, child, port => [new Pt(x, y), new Pt(x, port.Line), new Pt(port.At.X, port.Line), port.At]);
                    return;
                }

                _plan._layout.Mains.Add(child.Line);
                Place(child.Id, x, child.Line, up ? Travel.Up : Travel.Down, y);
                var at = _plan._layout.Positions[child.Id];
                Draw(child.Line, id, _plan._detour.TryGetValue(child.Id, out var detour)
                    ? [new Pt(x, y), .. detour, at]
                    : [new Pt(x, y), new Pt(x, at.Y), at]);
            }

            private void DrawAside(string id, Child child, double x, double y, double track, bool up, bool aside)
            {
                MinX = Math.Min(MinX, track);
                MaxX = Math.Max(MaxX, track);
                var turn = aside ? y : up ? y - 6 : y + 6;
                if (child.IsLeaf)
                {
                    DrawLeaf(id, child, port => [new Pt(x, y), new Pt(x, turn), new Pt(track, turn), new Pt(track, port.Line), new Pt(port.At.X, port.Line), port.At]);
                    return;
                }

                _plan._layout.Mains.Add(child.Line);
                Place(child.Id, track, child.Line, up ? Travel.Up : Travel.Down, turn);
                var at = _plan._layout.Positions[child.Id];
                Draw(child.Line, id, _plan._detour.TryGetValue(child.Id, out var detour)
                    ? [new Pt(x, y), new Pt(x, turn), new Pt(track, turn), .. detour, at]
                    : [new Pt(x, y), new Pt(x, turn), new Pt(track, turn), new Pt(track, at.Y), at]);
            }
        }

        private static List<Pt> Clean(List<Pt> points)
        {
            var result = new List<Pt>();
            foreach (var p in points)
            {
                if (result.Count > 0 && Math.Abs(result[^1].X - p.X) < 0.01 && Math.Abs(result[^1].Y - p.Y) < 0.01) continue;
                if (result.Count > 1 && (SameLine(result[^2].X, result[^1].X, p.X) || SameLine(result[^2].Y, result[^1].Y, p.Y)))
                    result.RemoveAt(result.Count - 1);
                result.Add(p);
            }

            return result;

            static bool SameLine(double a, double b, double c) => Math.Abs(a - b) < 0.01 && Math.Abs(b - c) < 0.01;
        }
    }

    /// <summary>Height of the supply line leaving the top piece of plant.</summary>
    private double PlantLine(Circuit circuit, double fallback) =>
        circuit.Sources.Select(id => Positions[id].Y + _supplyOffset.GetValueOrDefault(id)).DefaultIfEmpty(fallback).Min();
}

internal static class NetExtensions
{
    public static Net With(this Net net, IEnumerable<Conductor> conductors)
    {
        net.Conductors.AddRange(conductors);
        return net;
    }
}
