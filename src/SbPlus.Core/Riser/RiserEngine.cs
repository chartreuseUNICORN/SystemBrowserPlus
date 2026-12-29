using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Symbols;
using Edge = Microsoft.Msagl.Drawing.Edge;
using Node = Microsoft.Msagl.Drawing.Node;

namespace SbPlus.Core.Riser;

/// <summary>
/// Turns a <see cref="RiserLayout"/> into MSAGL geometry: node centres, line routes,
/// and the floor lines, pipe sizes and crossings the pane and the SVG export draw on top.
/// </summary>
internal static class RiserEngine
{
    /// <summary>A leg shorter than this is not visible as one.</summary>
    private const double ShortestLeg = 1;

    public static void Layout(Graph graph, RiserDiagram diagram, MeasureLabel measure)
    {
        var skeleton = new RiserSkeleton(diagram.Graph);
        var layout = new RiserLayout(skeleton, diagram, id => ExtentOf(graph.FindNode(id)), (id, lines) => Attach(graph.FindNode(id), lines));
        layout.Run();
        foreach (var node in graph.Nodes)
        {
            // Room for labels was only needed to place things; lines end on the symbol itself.
            if (SymbolPlacement.Of(node) is not { Glyph: not null } placement) continue;
            placement.LabelDrop = 0;
            SetBox(node, placement);
        }

        foreach (var (id, drop) in layout.LabelDrops) SymbolPlacement.Of(graph.FindNode(id))!.LabelDrop = drop;

        var positions = layout.Positions;
        var lines = LinesByEnds(graph);
        var pieces = new List<(Edge Edge, List<Pt> Route)>();
        foreach (var (conductor, route) in layout.Routes)
            pieces.AddRange(Cut(graph, skeleton, conductor, route, positions, lines));

        TurnPumps(graph, skeleton, pieces);

        PlaceLoose(skeleton, diagram.Graph, layout, positions);
        foreach (var (stub, parent, edge) in skeleton.Stubs)
            pieces.AddRange(PlaceStub(graph, skeleton, stub, parent, edge, positions, pieces, lines));

        // The tees with a dead end, which only now has a place.
        var shaped = pieces.Select(p => p.Edge.UserData is SysEdge e ? new TeeShape.Line(p.Edge.Source, p.Edge.Target, e, e, p.Route) : null).ToList();
        TeeShape.Straighten(shaped.OfType<TeeShape.Line>().ToList(), skeleton, positions, id => Covered(graph.FindNode(id)));
        pieces = pieces.Zip(shaped, (p, s) => (p.Edge, s?.Route ?? p.Route)).ToList();

        foreach (var (edge, route) in pieces)
        {
            DropJog(route, positions[edge.Target]);
            route.Reverse();
            DropJog(route, positions[edge.Source]);
            route.Reverse();
        }

        TurnToLines(graph, pieces, layout);
        FaceFreeSides(graph, skeleton, positions, pieces);

        foreach (var id in layout.PumpsAboveReturn)
        {
            if (SymbolPlacement.Of(graph.FindNode(id)) is { } pump) pump.LabelSide = Side.Top;
        }

        foreach (var id in layout.SourcePumps)
        {
            if (SymbolPlacement.Of(graph.FindNode(id)) is { QuarterTurns: 0 or 2 } pump) pump.LabelSide = Side.Bottom;
        }

        foreach (var node in graph.Nodes)
        {
            var at = positions[node.Id];
            node.GeometryNode.Center = new Point(at.X, -at.Y);
        }

        foreach (var (edge, route) in pieces)
            SchematicLayoutEngine.SetCurve(edge, Trim(edge, route, layout).Select(p => new Point(p.X, -p.Y)).ToList());
        foreach (var edge in graph.Edges.Where(e => pieces.All(p => p.Edge != e)))
            SchematicLayoutEngine.SetCurve(edge, [edge.SourceNode.GeometryNode.Center, edge.TargetNode.GeometryNode.Center]);

        SchematicLayoutEngine.UpdateBounds(graph);
        var box = graph.GeometryGraph.BoundingBox;
        var nameWidth = layout.Floors.Select(f => measure(f.Name, RiserDiagram.FloorTextHeight).Width).DefaultIfEmpty(0).Max();
        var left = Math.Min(box.Left, 0) - (layout.Floors.Count > 0 ? 10 : 0);
        var right = Math.Max(box.Right, left + nameWidth) + 10;
        diagram.Floors = layout.Floors.Select(f => new FloorLine(f.Name, left, right, -f.Y)).ToList();
        diagram.Crossings = Crossings(pieces);
        diagram.Texts = Sizes(skeleton, layout, measure)
            .Where(t => graph.Nodes.All(n => !n.GeometryNode.BoundingBox.Intersects(Box(t, measure)))).ToList();

        if (diagram.Floors.Count > 0)
        {
            box.Add(new Point(left, diagram.Floors.Min(f => f.Y) - 4));
            box.Add(new Point(right, diagram.Floors.Max(f => f.Y) + 4));
        }

        graph.GeometryGraph.BoundingBox = box;
        diagram.Bounds = box;
    }

    private static Extent ExtentOf(Node node)
    {
        if (SymbolPlacement.Of(node) is { Glyph: { } glyph } placement)
        {
            var label = placement.LabelWidth > 0;
            var extent = new Extent(glyph.Width, glyph.Height, placement.LabelWidth,
                label ? placement.LabelHeight + SymbolPlacement.LabelGap : 0);
            if (!glyph.Rotates || glyph.Ports.Count != 2) return extent;
            var (_, top, _, bottom) = GlyphOutline.Bounds(glyph);
            return extent with { Body = Math.Min(-top, bottom) };
        }

        var box = node.GeometryNode.BoundingBox;
        return new Extent(box.Width, box.Height, 0, 0);
    }

    /// <summary>
    /// The connection points for the lines of a piece of equipment, or null when its symbol has none of the user's.
    /// Equipment stays upright in this drawing.
    /// </summary>
    private static Attachment[]? Attach(Node node, IReadOnlyList<(SysEdge Line, Side From)> lines)
    {
        if (SymbolPlacement.Of(node) is not { Glyph: { Ports.Count: > 0, OneLinePerPort: true } glyph } placement) return null;
        var ends = lines.Select(l =>
        {
            var (x, y) = PortAssigner.Outward(l.From);
            var atSource = l.Line.SourceId == node.Id;
            var flow = EdgeFlow.Get(l.Line);
            bool? flowsIn = flow == FlowSense.Unknown ? null : (flow == FlowSense.Reverse) == atSource;
            return SchematicLayoutEngine.WithLink(new LineEnd(x, y, flowsIn), placement, l.Line, atSource ? l.Line.SourceEnd : l.Line.TargetEnd);
        }).ToList();
        return PortAssigner.Assign(glyph with { CanRotate = false }, glyph.Width, glyph.Height, placement.Snap, ends, true).Ends;
    }

    /// <summary>What a symbol covers as it is turned now, with room for its label below.</summary>
    private static (Pt Min, Pt Max) Covered(Node node)
    {
        var size = ExtentOf(node);
        // A tee may still be turned, so all of its box counts.
        if (SymbolPlacement.Of(node) is not { Glyph.Ports.Count: 2 } placement) return size.Box;
        var drawn = GlyphOutline.Drawn(placement);
        return (new Pt(drawn.Left, drawn.Top), new Pt(drawn.Right, drawn.Bottom + size.LabelHeight));
    }

    private static Dictionary<(string, string), Queue<Edge>> LinesByEnds(Graph graph) =>
        graph.Edges.GroupBy(e => Key(e.Source, e.Target)).ToDictionary(g => g.Key, g => new Queue<Edge>(g));

    private static (string, string) Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

    /// <summary>Cuts a route at the valves and fittings on it and gives each piece to its line.</summary>
    private static IEnumerable<(Edge, List<Pt>)> Cut(
        Graph graph, RiserSkeleton skeleton, Conductor conductor, List<Pt> route, Dictionary<string, Pt> positions,
        Dictionary<(string, string), Queue<Edge>> lines)
    {
        var from = conductor.A;
        var index = 0;
        var start = route[0];
        var expected = conductor.Inner.Count > 0 ? skeleton.RunsForward(conductor) : null;
        for (var i = 0; i < conductor.Edges.Count; i++)
        {
            var to = i < conductor.Inner.Count ? conductor.Inner[i] : conductor.B;
            var piece = new List<Pt> { start };
            if (i < conductor.Inner.Count)
            {
                var at = positions[to];
                while (index < route.Count - 1 && !Lies(at, route[index], route[index + 1])) piece.Add(route[++index]);
                piece.Add(at);
                start = at;
                Turn(graph.FindNode(to), route[index], route[index + 1], conductor.IsReturn, conductor.Edges[i], from, expected);
            }
            else piece.AddRange(route.Skip(index + 1));
            // A tee on a bend ends one piece and starts the next at the same point.
            if (piece.Count > 2 && piece[0] == piece[1]) piece.RemoveAt(0);

            if (lines.TryGetValue(Key(from, to), out var queue) && queue.TryDequeue(out var edge))
            {
                if (edge.Source != from) piece.Reverse();
                yield return (edge, piece);
            }

            from = to;
        }
    }

    private static bool Lies(Pt p, Pt a, Pt b) =>
        p.X >= Math.Min(a.X, b.X) - 0.1 && p.X <= Math.Max(a.X, b.X) + 0.1
        && p.Y >= Math.Min(a.Y, b.Y) - 0.1 && p.Y <= Math.Max(a.Y, b.Y) + 0.1;

    /// <summary>Points an in-line symbol along its line, with the flow when that is known.</summary>
    private static void Turn(Node node, Pt a, Pt b, bool isReturn, SysEdge line, string from, bool? expected = null)
    {
        if (SymbolPlacement.Of(node) is not { Glyph: { } glyph } placement || !glyph.Rotates) return;
        if (glyph == SymbolLibrary.Get(SymbolKind.Elbow)) placement.Glyph = SymbolLibrary.StraightElbow;

        var flow = EdgeFlow.Get(line);
        // On a symbol without a direction it only decides the side of an actuator: up, or down on return,
        // whatever is known of the flow, so that the drawing does not depend on it.
        if (!placement.HasDirection && glyph.Ports.All(p => p.Wide is null)) (flow, expected) = (FlowSense.Unknown, null);
        var forward = flow == FlowSense.Unknown
            ? expected ?? !isReturn == (b.X > a.X || (b.X == a.X && b.Y < a.Y))
            : (flow == FlowSense.Forward) == (line.SourceId == from);
        if (forward) Turn(node, a, b); else Turn(node, b, a);
        if (isReturn && placement.LabelSide == Side.Top) placement.LabelSide = Side.Bottom;
    }

    /// <summary>Points the pumps that lines end at with the flow; those on a line are turned with it.</summary>
    private static void TurnPumps(Graph graph, RiserSkeleton skeleton, List<(Edge Edge, List<Pt> Route)> pieces)
    {
        foreach (var id in skeleton.Conductors.SelectMany(c => new[] { c.A, c.B }).Where(skeleton.IsPump).Distinct())
        {
            var node = graph.FindNode(id);
            var lines = pieces.Where(p => p.Route.Count > 1 && p.Edge.UserData is SysEdge && (p.Edge.Source == id || p.Edge.Target == id)).ToList();
            if (lines.Count != 2 || SymbolPlacement.Of(node) is not { } placement) continue;

            var (edge, route) = lines.OrderBy(p => EdgeFlow.Get((SysEdge)p.Edge.UserData) == FlowSense.Unknown).First();
            var (a, b) = edge.Target == id ? (route[^2], route[^1]) : (route[0], route[1]);
            var line = (SysEdge)edge.UserData;
            var side = placement.LabelSide;
            // Found by what it connects: a line that carries an arrow is a copy of the skeleton's.
            var own = skeleton.At(id).Where(c => (c.A == id ? c.Edges[0] : c.Edges[^1]) is var e
                && Key(e.SourceId, e.TargetId) == Key(line.SourceId, line.TargetId)).ToList();
            // The line and the edge can run opposite ways: compare whether each enters the pump. A pump
            // piped in a ring has two lines between the same ends, which tell nothing.
            var expected = own.Count == 1 && skeleton.RunsForward(own[0]) is { } forward
                ? forward == ((own[0].B == id) == (edge.Target == id)) : (bool?)null;
            Turn(node, a, b, PipeData.Text(line.Metadata, PipeData.Side) == PipeData.Return, line, edge.Source, expected);
            placement.LabelSide = side;
        }
    }

    /// <summary>Points a symbol from one point to the other.</summary>
    private static void Turn(Node node, Pt a, Pt b)
    {
        if (SymbolPlacement.Of(node) is not { Glyph.Rotates: true } placement) return;
        placement.QuarterTurns = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y) ? (b.X >= a.X ? 0 : 2) : b.Y > a.Y ? 1 : 3;
        placement.LabelSide = placement.QuarterTurns % 2 != 0 ? Side.Right : Side.Top;
        SetBox(node, placement);
    }

    /// <summary>
    /// Removes a last leg too short to see, which would pass for the side the line arrives from.
    /// The leg before it slides into line.
    /// </summary>
    private static void DropJog(List<Pt> route, Pt end)
    {
        for (var i = route.Count - 1; i > 0; i--)
            if (Same(route[i], route[i - 1])) route.RemoveAt(i);
        if (route.Count < 3 || !Same(route[^1], end)) return;
        Pt corner = route[^2], before = route[^3];
        double dx = end.X - corner.X, dy = end.Y - corner.Y;
        if (Math.Abs(dx) + Math.Abs(dy) >= ShortestLeg) return;
        route[^3] = new Pt(before.X + dx, before.Y + dy);
        route.RemoveAt(route.Count - 2);

        static bool Same(Pt a, Pt b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 0.01;
    }

    /// <summary>
    /// Turns tees and other symbols with three or more connection points so that each drawn line
    /// meets one of them. Only the lines count, whichever of them the layout treats as the branch.
    /// </summary>
    private static void TurnToLines(Graph graph, List<(Edge Edge, List<Pt> Route)> pieces, RiserLayout layout)
    {
        var ends = new Dictionary<Node, List<LineEnd>>();
        foreach (var (edge, route) in pieces)
        {
            if (route.Count < 2) continue;
            var flow = edge.UserData is SysEdge line ? EdgeFlow.Get(line) : FlowSense.Unknown;
            Add(edge.SourceNode, route, flow, FlowSense.Reverse);
            Add(edge.TargetNode, Enumerable.Reverse(route).ToList(), flow, FlowSense.Forward);
        }

        foreach (var (node, lines) in ends)
        {
            var placement = SymbolPlacement.Of(node)!;
            var glyph = placement.Glyph!;
            var (turns, attached) = PortAssigner.Assign(glyph, glyph.Width, glyph.Height, placement.Snap, lines, true);
            placement.QuarterTurns = turns;
            placement.LabelSide = SchematicLayoutEngine.FreeSide(attached, true);
            SetBox(node, placement);
        }

        void Add(Node node, List<Pt> route, FlowSense sense, FlowSense inwards)
        {
            if (SymbolPlacement.Of(node)?.Glyph is not { Rotates: true, Ports.Count: > 2 } || layout.LabelDrops.ContainsKey(node.Id)) return;
            var next = route.Where(p => Math.Abs(p.X - route[0].X) + Math.Abs(p.Y - route[0].Y) > 0.01).DefaultIfEmpty(route[0]).First();
            if (!ends.TryGetValue(node, out var lines)) ends[node] = lines = [];
            lines.Add(new LineEnd(next.X - route[0].X, next.Y - route[0].Y, sense == FlowSense.Unknown ? null : sense == inwards));
        }
    }

    /// <summary>
    /// Turns a valve round when its actuator would sit on another line or symbol and the other side
    /// is clearer. A symbol that shows a direction stays as it is.
    /// </summary>
    private static void FaceFreeSides(Graph graph, RiserSkeleton skeleton, Dictionary<string, Pt> positions, List<(Edge Edge, List<Pt> Route)> pieces)
    {
        var symbols = graph.Nodes.Where(n => SymbolPlacement.Of(n)?.Glyph is not null).ToList();
        var drawn = symbols.ToDictionary(n => n, n => DrawnAt(n));
        foreach (var node in symbols)
        {
            var placement = SymbolPlacement.Of(node)!;
            if (placement.Glyph is not { Rotates: true, Ports.Count: 2 } glyph || placement.HasDirection || glyph.Ports.Any(p => p.Wide is not null)
                || skeleton.IsEquipment(node.Id) || skeleton.IsPump(node.Id)) continue;

            var now = InTheWay();
            if (now == (0, 0)) continue;
            var before = drawn[node];
            placement.QuarterTurns = (placement.QuarterTurns + 2) % 4;
            drawn[node] = DrawnAt(node);
            if (InTheWay().CompareTo(now) >= 0)
            {
                placement.QuarterTurns = (placement.QuarterTurns + 2) % 4;
                drawn[node] = before;
            }

            // What it lies on counts first, what it only touches after that.
            (int, int) InTheWay() => (Met(-0.5), Met(1));

            int Met(double margin)
            {
                var own = drawn[node];
                return drawn.Count(o => o.Key != node && Meets(o.Value.Left, o.Value.Top, o.Value.Right, o.Value.Bottom))
                    + pieces.Where(p => p.Edge.SourceNode != node && p.Edge.TargetNode != node)
                        .Sum(p => p.Route.Zip(p.Route.Skip(1), (a, b) =>
                            Meets(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)) ? 1 : 0).Sum());

                bool Meets(double left, double top, double right, double bottom) =>
                    left < own.Right + margin && right > own.Left - margin && top < own.Bottom + margin && bottom > own.Top - margin;
            }
        }

        (double Left, double Top, double Right, double Bottom) DrawnAt(Node node)
        {
            var (at, box) = (positions[node.Id], GlyphOutline.Drawn(SymbolPlacement.Of(node)!));
            return (at.X + box.Left, at.Y + box.Top, at.X + box.Right, at.Y + box.Bottom);
        }
    }

    private static void SetBox(Node node, SymbolPlacement placement) =>
        node.GeometryNode.BoundaryCurve = CurveFactory.CreateRectangle(placement.DrawnWidth, placement.DrawnHeight, new Point());

    /// <summary>
    /// Gives everything the layout did not reach a place right of the drawing: equipment with no
    /// pipe to other equipment goes on its own floor, bare pipework into columns after that.
    /// </summary>
    private static void PlaceLoose(RiserSkeleton skeleton, SystemGraph system, RiserLayout layout, Dictionary<string, Pt> positions)
    {
        const double unitWidth = 130, pipeWidth = 40;
        if (positions.Count == system.Nodes.Count) return;

        var rows = system.Nodes.Where(n => positions.ContainsKey(n.Id) && layout.IsLoad(n.Id))
            .GroupBy(n => PipeData.EquipmentFloor(n)?.Name ?? "")
            .ToDictionary(g => g.Key, g => positions[g.First().Id].Y);
        var stubs = skeleton.Stubs.Select(s => s.Node).ToHashSet(StringComparer.Ordinal);
        var loose = system.Nodes.Where(n => !positions.ContainsKey(n.Id) && !stubs.Contains(n.Id))
            .ToLookup(n => skeleton.IsEquipment(n.Id) || skeleton.IsPump(n.Id));
        var top = positions.Count == 0 ? 0 : positions.Values.Min(p => p.Y);
        var bottom = positions.Count == 0 ? 0 : positions.Values.Max(p => p.Y);

        var right = layout.Right + unitWidth / 2;
        var used = new Dictionary<double, int>();
        foreach (var node in loose[true])
        {
            var y = rows.GetValueOrDefault(PipeData.EquipmentFloor(node)?.Name ?? "", bottom);
            var column = used[y] = used.GetValueOrDefault(y) + 1;
            positions[node.Id] = new Pt(layout.Right + unitWidth * column, y);
            right = Math.Max(right, layout.Right + unitWidth * (column + 0.5));
        }

        foreach (var node in loose[false])
            positions[node.Id] = new Pt(right += pipeWidth, top);
    }

    private static IEnumerable<(Edge, List<Pt>)> PlaceStub(
        Graph graph, RiserSkeleton skeleton, string stub, string parent, SysEdge line, Dictionary<string, Pt> positions,
        List<(Edge Edge, List<Pt> Route)> pieces, Dictionary<(string, string), Queue<Edge>> lines)
    {
        if (!positions.TryGetValue(parent, out var at)) yield break;

        // In line with the pipe it is the end of, when the model says which and that side is free.
        var used = new HashSet<(int, int)>();
        var straight = new List<(int X, int Y)>();
        foreach (var (edge, route) in pieces.Where(p => p.Edge.Source == parent || p.Edge.Target == parent))
        {
            var (x, y) = edge.Source == parent ? Heading(route[0], route[1]) : Heading(route[^1], route[^2]);
            used.Add((x, y));
            if (edge.UserData is SysEdge other && skeleton.IsRun(parent, line, other)) straight.Add((-x, -y));
        }

        // Past a valve on the way to a dead end the pipe simply goes on.
        if (used.Count == 1 && !skeleton.IsEquipment(parent)) straight.AddRange(used.Select(d => (-d.Item1, -d.Item2)));

        (int X, int Y)[] choices = [.. straight, (0, 1), (1, 0), (0, -1), (-1, 0)];
        // Measured from the outline, so a stub on equipment is not hidden under its symbol.
        var box = graph.FindNode(parent).GeometryNode.BoundingBox;
        var size = ExtentOf(graph.FindNode(stub));
        var half = Math.Max(size.Width, size.Height) / 2;
        // Of the places it can go, in order of preference, the first where nothing is in its way.
        var spots = choices.Where(d => !used.Contains(d)).DefaultIfEmpty((X: 1, Y: 0))
            .SelectMany(d => new[] { 24, 15, 40, 60, 80, 100 }.Select(far => new Pt(at.X + d.X * (far + box.Width / 2), at.Y + d.Y * (far + box.Height / 2))))
            .Distinct();
        var to = at;
        var fewest = int.MaxValue;
        foreach (var spot in spots)
        {
            var count = InTheWay(spot);
            if (count < fewest) (to, fewest) = (spot, count);
            if (count == 0) break;
        }

        positions[stub] = to;
        // A dead end faces the pipe it closes, whichever way that pipe is thought to flow.
        Turn(graph.FindNode(stub), at, to);
        if (lines.TryGetValue(Key(stub, parent), out var queue) && queue.TryDequeue(out var drawn))
            yield return (drawn, drawn.Source == parent ? [at, to] : [to, at]);

        // Symbols under the new symbol or on its line, and other lines under the new symbol.
        int InTheWay(Pt p) =>
            positions.Count(o => o.Key != parent && (Covers(o.Key, o.Value, p, p, half) || Covers(o.Key, o.Value, at, p, 1)))
            + pieces.Sum(piece => piece.Route.Zip(piece.Route.Skip(1), (a, b) => Touches(p, half, half, a, b, 1) ? 1 : 0).Sum());

        bool Covers(string id, Pt center, Pt a, Pt b, double margin)
        {
            var e = ExtentOf(graph.FindNode(id));
            // A tee may still be turned, so it counts as square.
            var isFixed = skeleton.IsEquipment(id) || skeleton.IsPump(id);
            var (width, height) = isFixed ? (e.Width, e.Height) : (Math.Max(e.Width, e.Height), Math.Max(e.Width, e.Height));
            return Touches(center, width / 2, height / 2, a, b, margin);
        }

        static bool Touches(Pt center, double halfWidth, double halfHeight, Pt a, Pt b, double margin) =>
            Math.Min(a.X, b.X) < center.X + halfWidth + margin && Math.Max(a.X, b.X) > center.X - halfWidth - margin
            && Math.Min(a.Y, b.Y) < center.Y + halfHeight + margin && Math.Max(a.Y, b.Y) > center.Y - halfHeight - margin;

        static (int, int) Heading(Pt a, Pt b) =>
            (Math.Abs(b.X - a.X) < 0.01 ? 0 : Math.Sign(b.X - a.X), Math.Abs(b.Y - a.Y) < 0.01 ? 0 : Math.Sign(b.Y - a.Y));
    }

    /// <summary>Ends each line at the edge of the symbols it joins rather than at their centres.</summary>
    private static List<Pt> Trim(Edge edge, List<Pt> route, RiserLayout layout)
    {
        var result = route.ToList();
        if (result.Count < 2) return [result[0], result[0]];
        result[0] = Clip(edge.SourceNode, result[0], result[1]);
        result[^1] = Clip(edge.TargetNode, result[^1], result[^2]);
        return result;

        Pt Clip(Node node, Pt end, Pt next)
        {
            // A connection point can be anywhere, also in the middle.
            if (layout.LabelDrops.ContainsKey(node.Id)) return end;
            var center = node.GeometryNode.Center;
            // Lines to equipment already end at the edge of its box.
            if (Math.Abs(center.X - end.X) > ShortestLeg || Math.Abs(-center.Y - end.Y) > ShortestLeg)
                return OntoOutline(node, new Pt(end.X - center.X, end.Y + center.Y)) is var (x, y) ? new Pt(center.X + x, y - center.Y) : end;
            var box = node.GeometryNode.BoundingBox;
            double dx = next.X - end.X, dy = next.Y - end.Y;
            var length = Math.Abs(dx) + Math.Abs(dy);
            if (length < 0.01) return end;
            var cut = Math.Min(Math.Abs(dx) >= Math.Abs(dy) ? box.Width / 2 : box.Height / 2, length * 0.45);
            return new Pt(end.X + dx / length * cut, end.Y + dy / length * cut);
        }
    }

    /// <summary>Straight in from the edge of a symbol without connection points to what is drawn of it.</summary>
    private static (double X, double Y)? OntoOutline(Node node, Pt edge)
    {
        if (SymbolPlacement.Of(node) is not { Glyph: { Ports.Count: 0 } glyph, QuarterTurns: 0 }) return null;
        double x = Math.Abs(edge.X) - glyph.Width / 2, y = Math.Abs(edge.Y) - glyph.Height / 2;
        if (Math.Min(Math.Abs(x), Math.Abs(y)) > 0.5) return null;
        var side = Math.Abs(x) < Math.Abs(y) ? edge.X > 0 ? Side.Right : Side.Left : edge.Y > 0 ? Side.Bottom : Side.Top;
        var at = GlyphOutline.Reach(glyph, 0, new Attachment(edge.X, edge.Y, side));
        // Where nothing is drawn behind it the line would have to turn.
        return Math.Abs(side is Side.Left or Side.Right ? at.Y - edge.Y : at.X - edge.X) < 0.01 ? (at.X, at.Y) : null;
    }

    private static List<Crossing> Crossings(List<(Edge Edge, List<Pt> Route)> pieces)
    {
        var level = new List<(Edge Edge, Pt A, Pt B)>();
        var upright = new List<(Edge Edge, Pt A, Pt B)>();
        foreach (var (edge, route) in pieces)
        {
            for (var i = 1; i < route.Count; i++)
                (Math.Abs(route[i].Y - route[i - 1].Y) < 0.01 ? level : upright).Add((edge, route[i - 1], route[i]));
        }

        var result = new List<Crossing>();
        foreach (var h in level)
        {
            foreach (var v in upright)
            {
                double x = v.A.X, y = h.A.Y;
                if (h.Edge != v.Edge
                    && x > Math.Min(h.A.X, h.B.X) + 1 && x < Math.Max(h.A.X, h.B.X) - 1
                    && y > Math.Min(v.A.Y, v.B.Y) + 1 && y < Math.Max(v.A.Y, v.B.Y) - 1)
                    result.Add(new Crossing(new Point(x, -y), h.Edge, v.Edge, true));
            }
        }

        return result;
    }

    /// <summary>
    /// Pipe sizes, once per supply and return pair: on the supply, and on a return that differs.
    /// </summary>
    private static Rectangle Box(LineText text, MeasureLabel measure)
    {
        var (width, height) = measure(text.Text, RiserDiagram.SizeTextHeight);
        return new Rectangle(text.Center - new Point(width / 2, height / 2), text.Center + new Point(width / 2, height / 2));
    }

    private static List<LineText> Sizes(RiserSkeleton skeleton, RiserLayout layout, MeasureLabel measure)
    {
        var supplySize = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var c in layout.Routes.Keys.Where(c => !c.IsReturn))
            foreach (var id in new[] { c.A, c.B }.Where(skeleton.IsEquipment))
                supplySize.TryAdd(id, c.Size);

        var result = new List<LineText>();
        foreach (var (conductor, route) in layout.Routes)
        {
            if (conductor.Size is not { } size) continue;
            var load = new[] { conductor.A, conductor.B }.FirstOrDefault(id => layout.IsLoad(id));
            if (conductor.IsReturn && (load is null || supplySize.GetValueOrDefault(load) is not { } paired || paired == size)) continue;
            if (load is null && !layout.Mains.Contains(conductor)) continue;

            var (width, height) = measure(size, RiserDiagram.SizeTextHeight);
            var toLoad = load is not null && conductor.A == load ? Enumerable.Reverse(route).ToList() : route;
            // Beside connection points the line can go round the unit; the size belongs before that.
            var last = toLoad.Count - (load is null ? 1 : layout.PointsAtEnd.GetValueOrDefault((conductor, load), 1));
            // On a drop the size belongs on the level stretch before it.
            if (last > 1 && toLoad[last].X == toLoad[last - 1].X) last--;
            if (load is not null && Math.Abs(toLoad[last].X - toLoad[last - 1].X) > width + 8)
            {
                var y = toLoad[last].Y + (conductor.IsReturn ? 1 : -1) * (height / 2 + 2);
                result.Add(new LineText(size, new Point(toLoad[last].X - width / 2 - 8, -y)));
            }

            if (!layout.Mains.Contains(conductor) || conductor.IsReturn) continue;
            for (var i = 1; i < route.Count; i++)
            {
                if (Math.Abs(route[i].Y - route[i - 1].Y) < 2 * height || route[i].X != route[i - 1].X) continue;
                result.Add(new LineText(size, new Point(route[i].X - width / 2 - 5, -(route[i].Y + route[i - 1].Y) / 2)));
                break;
            }
        }

        return result;
    }
}
