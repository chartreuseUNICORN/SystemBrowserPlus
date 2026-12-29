using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.Layout.Layered;
using Microsoft.Msagl.Miscellaneous;
using Microsoft.Msagl.Routing.Rectilinear;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Serialization;
using Edge = Microsoft.Msagl.Drawing.Edge;
using Node = Microsoft.Msagl.Drawing.Node;

namespace SbPlus.Core.Symbols;

/// <summary>Width and height of a label, in diagram units.</summary>
public delegate (double Width, double Height) MeasureLabel(string text, double fontSize);

/// <summary>
/// Lays out a graph prepared by <see cref="SymbolComposer"/>: MSAGL places the components, then
/// symbols are turned to face their neighbours and every line is routed orthogonally from one
/// connection point to the other with a straight run-in at both ends. The result is a complete
/// geometry graph, so the viewer must be told not to compute its own layout.
/// </summary>
public static class SchematicLayoutEngine
{
    /// <summary>Clearance kept between a routed line and a component or label.</summary>
    private const double ObstaclePadding = 3;

    /// <summary>
    /// Above this many lines, obstacle-avoiding routing gives way to simple three-leg routes
    /// between the same connection points.
    /// </summary>
    internal const int ObstacleRoutingLimit = ProcessLoopLayout.RectilinearEdgeLimit;

    /// <summary>Lays out nodes and routes lines.</summary>
    public static void Layout(Graph graph, MeasureLabel measure)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(measure);

        graph.CreateGeometryGraph();
        var horizontal = IsHorizontalFlow(graph);

        foreach (var node in graph.Nodes)
            node.GeometryNode.BoundaryCurve = LayoutBoundary(graph, node, measure, horizontal);

        if (RiserDiagram.Of(graph) is { } riser)
        {
            RiserEngine.Layout(graph, riser, measure);
            return;
        }

        if (ConstructivePlan.Of(graph) is { } plan)
        {
            plan.PlaceNodes(graph, measure);
        }
        else
        {
            PlaceNodes(graph);
            StraightenRuns(graph, horizontal);
        }

        Reroute(graph);
    }

    /// <summary>
    /// Re-snaps every line to the current node positions, keeping the nodes where they are.
    /// Called after the user has dragged a component. Riser diagrams have fixed rows and tracks, so
    /// the pane lays those out again instead.
    /// </summary>
    public static void Reroute(Graph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (RiserDiagram.Of(graph) is not null) return;

        var horizontal = IsHorizontalFlow(graph);
        var ends = AttachLines(graph, horizontal);
        RouteLines(graph, ends);
        UpdateBounds(graph);
    }

    /// <summary>
    /// The first Sugiyama layers stack along geometry Y; a quarter-turn transformation moves
    /// them onto X (see <see cref="ProcessLoopLayout"/>). A constructive plan says it outright.
    /// </summary>
    private static bool IsHorizontalFlow(Graph graph) =>
        ConstructivePlan.Of(graph)?.Horizontal
        ?? (graph.LayoutAlgorithmSettings is SugiyamaLayoutSettings { Transformation: { } t }
            && Math.Abs(t[0, 1]) > Math.Abs(t[0, 0]));

    /// <summary>
    /// The space a node needs during placement. For symbols it is centred on the symbol and
    /// includes its label, so neither overlaps a neighbour whichever side the label ends up on.
    /// </summary>
    private static ICurve LayoutBoundary(Graph graph, Node node, MeasureLabel measure, bool horizontal)
    {
        var text = node.LabelText ?? "";
        var (labelWidth, labelHeight) = string.IsNullOrWhiteSpace(text) ? (0, 0) : measure(text, node.Label.FontSize);

        if (SymbolPlacement.Of(node) is { Glyph: { } glyph } placement)
        {
            placement.LabelWidth = placement.ShowLabel ? labelWidth : 0;
            placement.LabelHeight = placement.ShowLabel ? labelHeight : 0;
            if (placement.Board is { } board)
            {
                // The placer moves the ways apart later; the height is final.
                board.Measure(measure, (placement.LabelWidth, placement.LabelHeight));
                placement.ArrangeBoard(board.SideBySide());
                return CurveFactory.CreateRectangle(placement.DrawnWidth, placement.DrawnHeight, new Point());
            }

            if (ConstructivePlan.Of(graph) is { RunsTurn: true })
            {
                var size = glyph.Rotates ? Math.Max(glyph.Width, glyph.Height) : 0;
                var beside = placement.LabelWidth > 0 ? 2 * (placement.LabelWidth + SymbolPlacement.LabelGap) : 0;
                var above = placement.LabelWidth > 0 ? 2 * (placement.LabelHeight + SymbolPlacement.LabelGap) : 0;
                return CurveFactory.CreateRectangle(
                    Math.Max(glyph.Width, size) + beside, Math.Max(glyph.Height, size) + above, new Point());
            }

            var turned = glyph.Rotates && !horizontal;
            var (w, h) = turned ? (glyph.Height, glyph.Width) : (glyph.Width, glyph.Height);
            if (placement.LabelWidth > 0)
            {
                if (horizontal)
                    (w, h) = (Math.Max(w, placement.LabelWidth), h + 2 * (placement.LabelHeight + SymbolPlacement.LabelGap));
                else
                    (w, h) = (w + 2 * (placement.LabelWidth + SymbolPlacement.LabelGap), Math.Max(h, placement.LabelHeight));
            }

            return CurveFactory.CreateRectangle(w, h, new Point());
        }

        return NodeBoundaryCurves.GetNodeBoundaryCurve(node,
            Math.Max(graph.Attr.MinNodeWidth, labelWidth + 2 * node.Attr.LabelMargin),
            Math.Max(graph.Attr.MinNodeHeight, labelHeight + 2 * node.Attr.LabelMargin));
    }

    private static void PlaceNodes(Graph graph)
    {
        var settings = graph.LayoutAlgorithmSettings;
        var routing = settings.EdgeRoutingSettings.EdgeRoutingMode;

        // Two facing run-ins must fit between neighbours.
        if (settings is SugiyamaLayoutSettings sugiyama)
        {
            var longest = graph.Nodes.Select(n => SymbolPlacement.Of(n)?.RunIn ?? 0).DefaultIfEmpty(0).Max();
            var needed = 2 * longest + 4 * ObstaclePadding;
            sugiyama.LayerSeparation = Math.Max(sugiyama.LayerSeparation, needed);
            sugiyama.NodeSeparation = Math.Max(sugiyama.NodeSeparation, Math.Min(needed, 60));
        }

        try
        {
            // Every line is routed again below, so the cheapest mode will do here.
            settings.EdgeRoutingSettings.EdgeRoutingMode = EdgeRoutingMode.StraightLine;
            LayoutHelpers.CalculateLayout(graph.GeometryGraph, settings, null);
        }
        finally
        {
            settings.EdgeRoutingSettings.EdgeRoutingMode = routing;
        }
    }

    /// <summary>
    /// Sugiyama leaves consecutive components a few units out of line, which would show as a
    /// small jog between two connection points. Walking along the flow, each component that is
    /// slightly off its nearest upstream neighbour is moved into line if there is room.
    /// </summary>
    private static void StraightenRuns(Graph graph, bool horizontal)
    {
        const double maxShift = 16;
        double Along(Node n) => horizontal ? n.GeometryNode.Center.X : -n.GeometryNode.Center.Y;
        double Across(Node n) => horizontal ? n.GeometryNode.Center.Y : n.GeometryNode.Center.X;
        // Lines meet these at their centre line; equipment with several lines spreads them out.
        static bool MeetsAtCentre(Node n) =>
            SymbolPlacement.Of(n)?.Glyph?.Rotates == true || n.Edges.Count() == 1;

        var nodes = graph.Nodes.OrderBy(Along).ThenBy(Across).ToList();
        var done = new HashSet<Node>();
        foreach (var node in nodes)
        {
            if (MeetsAtCentre(node))
            {
                var shift = node.Edges
                    .Select(e => e.SourceNode == node ? e.TargetNode : e.SourceNode)
                    .Where(n => done.Contains(n) && MeetsAtCentre(n))
                    .Select(n => Across(n) - Across(node))
                    .OrderBy(Math.Abs)
                    .FirstOrDefault();
                if (shift != 0 && Math.Abs(shift) <= maxShift)
                {
                    var move = horizontal ? new Point(0, shift) : new Point(shift, 0);
                    var moved = node.GeometryNode.BoundingBox;
                    moved.Center += move;
                    if (!nodes.Any(n => n != node && n.GeometryNode.BoundingBox.Intersects(moved)))
                        node.GeometryNode.Center += move;
                }
            }

            done.Add(node);
        }
    }

    /// <param name="Port">Where the line crosses the edge of the component's box.</param>
    /// <param name="Tip">Where the line ends: on that edge, or straight in from it.</param>
    private readonly record struct End(Point Port, Point Outward, double RunIn, Point Tip);

    private static Dictionary<(Edge Edge, bool AtSource), End> AttachLines(Graph graph, bool horizontal)
    {
        var result = new Dictionary<(Edge, bool), End>();
        var leaving = ConstructivePlan.Of(graph)?.Leaving;
        var followRows = ConstructivePlan.Of(graph)?.LinesFollowRows == true;
        foreach (var node in graph.Nodes)
        {
            var center = node.GeometryNode.Center;
            var incident = node.OutEdges.Select(e => (Edge: e, AtSource: true))
                .Concat(node.InEdges.Select(e => (Edge: e, AtSource: false)))
                .ToList();

            var lines = incident.Select(i =>
            {
                var far = i.AtSource ? i.Edge.TargetNode : i.Edge.SourceNode;
                var other = far.GeometryNode.Center;
                double dx = other.X - center.X, dy = center.Y - other.Y;
                if (leaving is not null && leaving.TryGetValue((node.Id, far.Id), out var way)) (dx, dy) = (way.X, -way.Y);
                if (followRows) dy = Math.Sign(dy) * Math.Max(Math.Abs(dx), Math.Abs(dy));
                return new LineEnd(dx, dy, FlowsInto(i.Edge, i.AtSource));
            }).ToList();

            var placement = SymbolPlacement.Of(node);
            var glyph = placement?.Glyph;
            if (placement?.WideConnector is { } wide)
            {
                for (var i = 0; i < lines.Count; i++)
                    lines[i] = lines[i] with { Wide = ConnectorAt(incident[i].Edge, incident[i].AtSource) is { } id ? id == wide : null };
            }

            ApplyLinks(placement, incident, lines);
            var straight = StraightRuns(placement?.Component, incident);
            for (var i = 0; i < lines.Count; i++)
                lines[i] = lines[i] with { StraightOnTo = straight[i] };
            TieToNamedPorts(node, glyph, incident, lines);

            // A user symbol that replaces the elbow is always drawn as given.
            if (placement is not null && SymbolLibrary.ElbowForms(glyph) is var (bend, ahead))
            {
                glyph = PortAssigner.Mismatch(bend, lines, horizontal) <= PortAssigner.Mismatch(ahead, lines, horizontal)
                    ? bend
                    : ahead;
                placement.Glyph = glyph;
            }

            var box = node.GeometryNode.BoundingBox;
            var (turns, ends) = PortAssigner.Assign(
                glyph, box.Width, box.Height, placement?.Snap ?? default, lines, horizontal);

            if (placement is not null && glyph is not null)
            {
                placement.QuarterTurns = turns;
                if (SymbolLibrary.TakeoffForms(glyph) is var (upper, lower))
                    placement.Glyph = SlopesDown(node, lines, incident, placement) ? lower : upper;
                placement.LabelSide = FreeSide(ends, horizontal);
                node.GeometryNode.BoundaryCurve =
                    CurveFactory.CreateRectangle(placement.DrawnWidth, placement.DrawnHeight, center);
            }

            for (var i = 0; i < incident.Count; i++)
            {
                var (ox, oy) = PortAssigner.Outward(ends[i].Side);
                var outward = new Point(ox, -oy);
                var tip = new Point(center.X + ends[i].X, center.Y - ends[i].Y);
                if (glyph is null)
                    tip = OntoOutline(node.GeometryNode.BoundaryCurve, tip, outward);
                result[incident[i]] = new End(tip + outward * ends[i].Inset, outward, placement?.RunIn ?? 0, tip);
            }
        }

        return result;
    }

    /// <summary>
    /// Ties each circuit to its own way of a board, and the lines from above to the connection points
    /// for feeds, the one straightest above the component first.
    /// </summary>
    private static void TieToNamedPorts(
        Node node, SymbolGlyph? glyph, List<(Edge Edge, bool AtSource)> incident, List<LineEnd> lines)
    {
        var feedPorts = glyph?.Ports.Count(p => p.Name?.StartsWith(Switchboard.FeedPrefix, StringComparison.Ordinal) == true) ?? 0;
        if (feedPorts == 0) return;

        var board = SymbolPlacement.Of(node)?.Board;
        var feeds = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (WayOf(board, incident[i].Edge) is { } way)
                lines[i] = lines[i] with { Port = way };
            else if (lines[i].Dy < 0)
                feeds.Add(i);
        }

        var rank = 0;
        foreach (var i in feeds.OrderBy(i => Math.Abs(ComesFrom(i) - node.GeometryNode.Center.X)).ThenBy(i => i).ToList())
            lines[i] = lines[i] with { Port = NumberText.Invariant($"{Switchboard.FeedPrefix}{Math.Min(++rank, feedPorts)}") };

        // A line from a board starts at its breaker, which can be far from the middle of the board.
        double ComesFrom(int i)
        {
            var (edge, atSource) = incident[i];
            var other = atSource ? edge.TargetNode : edge.SourceNode;
            var from = SymbolPlacement.Of(other);
            var way = WayOf(from?.Board, edge);
            return other.GeometryNode.Center.X + (way is null ? 0 : from!.Glyph!.Ports.First(p => p.Name == way).X);
        }

        static string? WayOf(Switchboard? board, Edge edge) =>
            board is not null && edge.UserData is SysEdge line && Switchboard.KeyOf(line) is var key && board.HasWay(key) ? key : null;
    }

    /// <summary>Records the system of each line, and the connection point the user tied its connector to.</summary>
    private static void ApplyLinks(SymbolPlacement? placement, List<(Edge Edge, bool AtSource)> incident, List<LineEnd> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (incident[i].Edge.UserData is SysEdge line)
                lines[i] = WithLink(lines[i], placement, line, incident[i].AtSource ? line.SourceEnd : line.TargetEnd);
        }
    }

    internal static LineEnd WithLink(LineEnd at, SymbolPlacement? placement, SysEdge line, EdgeEndpoint? end) =>
        placement?.Glyph is { OneLinePerPort: true } glyph
            ? at with { System = line.SystemClassification, Port = placement.Link?.PortFor(end, line.SystemClassification, glyph) }
            : at;

    /// <summary>
    /// Whether flow runs into this end of the line, from <c>SysEdge.Metadata["FlowReversed"]</c>
    /// (true: target to source, false: source to target). Null when the model does not say.
    /// </summary>
    private static bool? FlowsInto(Edge edge, bool atSource) =>
        (edge.UserData as SysEdge)?.Metadata.GetValueOrDefault("FlowReversed") is bool reversed
            ? reversed == atSource
            : null;

    /// <summary>Id of the connector this end of the line joins, when the model says.</summary>
    private static int? ConnectorAt(Edge edge, bool atSource) =>
        edge.UserData is SysEdge line ? (atSource ? line.SourceEnd : line.TargetEnd)?.ConnectorId : null;

    /// <summary>
    /// For each line end, which other one it runs straight on to in the model. Turns
    /// may be drawn any way, but a straight run has to stay straight and its branches to turn off it.
    /// </summary>
    private static int?[] StraightRuns(SysNode? component, List<(Edge Edge, bool AtSource)> incident)
    {
        var result = new int?[incident.Count];
        if (component is null) return result;

        var ends = incident.Select(i => (
            Line: i.Edge.UserData as SysEdge,
            Far: SymbolPlacement.Of(i.AtSource ? i.Edge.TargetNode : i.Edge.SourceNode)?.Component)).ToList();
        for (var i = 0; i < ends.Count; i++)
        {
            for (var j = i + 1; j < ends.Count && result[i] is null; j++)
            {
                if (result[j] is not null || ends[i] is not { Line: { } a, Far: { } farA } || ends[j] is not { Line: { } b, Far: { } farB }
                    || !JunctionRun.Joins(component, a, farA, b, farB)) continue;
                result[i] = j;
                result[j] = i;
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a takeoff's sloped side must be the lower one of the unturned symbol. The slope eases
    /// the air round the corner, so it lies towards where the main's air comes from, or towards
    /// where it goes when the branch feeds the main. False when the model does not say.
    /// </summary>
    private static bool SlopesDown(
        Node takeoff, List<LineEnd> lines, List<(Edge Edge, bool AtSource)> incident, SymbolPlacement placement)
    {
        var onMain = lines.FindIndex(l => l.Wide == true);
        if (onMain < 0 || lines[onMain].FlowsIn is not { } mainFeedsBranch) return false;

        var (branch, atSource) = incident[onMain];
        var tap = atSource ? branch.TargetNode : branch.SourceNode;
        var other = tap.OutEdges.Select(e => (Edge: e, AtSource: true)).Concat(tap.InEdges.Select(e => (Edge: e, AtSource: false)))
            .Where(e => e.Edge != branch && FlowsInto(e.Edge, e.AtSource) == mainFeedsBranch)
            .Select(e => e.AtSource ? e.Edge.TargetNode : e.Edge.SourceNode)
            .FirstOrDefault(n => n != takeoff);
        if (other is null) return false;

        var along = other.GeometryNode.Center - tap.GeometryNode.Center;
        var (x, y) = placement.Rotated(0, 1);
        return x * along.X - y * along.Y > 1e-6;
    }

    internal static Side FreeSide(Attachment[] ends, bool horizontal)
    {
        Side[] preferred = horizontal
            ? [Side.Bottom, Side.Top, Side.Right, Side.Left]
            : [Side.Right, Side.Left, Side.Bottom, Side.Top];
        foreach (var side in preferred)
        {
            if (!ends.Any(e => e.Side == side)) return side;
        }

        return preferred[0];
    }

    /// <summary>Slides a point on the bounding box inwards onto a curved or slanted outline.</summary>
    private static Point OntoOutline(ICurve outline, Point port, Point outward)
    {
        var box = outline.BoundingBox;
        var probe = new LineSegment(port + outward, port - outward * (box.Width + box.Height));
        var hits = Curve.GetAllIntersections(probe, outline, true);
        return hits.Count == 0 ? port : hits.MinBy(h => (h.IntersectionPoint - probe.Start).LengthSquared)!.IntersectionPoint;
    }

    private static void RouteLines(Graph graph, Dictionary<(Edge Edge, bool AtSource), End> ends)
    {
        var obstacles = new List<(Node Node, Rectangle Box)>();
        foreach (var node in graph.Nodes)
        {
            obstacles.Add((node, node.GeometryNode.BoundingBox));
            // A label inside the symbol is no obstacle of its own.
            if (SymbolPlacement.Of(node)?.LabelInside is null && LabelBox(node) is { } label) obstacles.Add((node, label));
        }

        // MSAGL keeps these apart from the in- and out-edges, so they have no connection points.
        foreach (var node in graph.Nodes)
            DrawLoops(node);

        var edges = graph.Edges.Where(e => e.SourceNode != e.TargetNode).ToList();
        var starts = new Dictionary<(Edge, bool), Point>();
        foreach (var (key, end) in ends)
        {
            var node = key.AtSource ? key.Edge.SourceNode : key.Edge.TargetNode;
            starts[key] = end.Port + end.Outward * ClearRunIn(end, node, obstacles);
        }

        var middles = edges.Count <= ObstacleRoutingLimit
            ? RouteAroundObstacles(edges, starts, obstacles.Select(o => o.Box))
            : null;

        var routes = new List<List<Point>>(edges.Count);
        for (var i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            End from = ends[(edge, true)], to = ends[(edge, false)];
            Point a = starts[(edge, true)], b = starts[(edge, false)];
            var middle = middles?[i] ?? ThreeLegs(a, from.Outward, b, to.Outward);
            routes.Add(Simplify([from.Tip, a, .. middle, b, to.Tip]));
        }

        if (middles is not null)
        {
            var runIns = edges.Select(e => (RunInOf(e, true), RunInOf(e, false))).ToList();
            LineSeparator.Separate(
                routes, runIns, obstacles.Select(o => o.Box).ToList(), ConstructivePlan.Of(graph)?.Tracks ?? 0);
        }

        for (var i = 0; i < edges.Count; i++)
            SetCurve(edges[i], routes[i]);

        double RunInOf(Edge edge, bool atSource) => (starts[(edge, atSource)] - ends[(edge, atSource)].Tip).Length;
    }

    /// <summary>
    /// Draws lines that leave a component and come back to it, such as a ring main folded by the
    /// compact layout, as square loops around its top right corner.
    /// </summary>
    private static void DrawLoops(Node node)
    {
        const double reach = 12, spacing = 6;
        var outline = node.GeometryNode.BoundaryCurve;
        var box = outline.BoundingBox;
        var offset = reach;
        foreach (var edge in node.SelfEdges)
        {
            Point right = new(box.Right, box.Center.Y + box.Height / 4), top = new(box.Center.X + box.Width / 4, box.Top);
            SetCurve(edge,
            [
                OntoOutline(outline, right, new Point(1, 0)),
                new Point(box.Right + offset, right.Y),
                new Point(box.Right + offset, box.Top + offset),
                new Point(top.X, box.Top + offset),
                OntoOutline(outline, top, new Point(0, 1)),
            ]);
            offset += spacing;
        }
    }

    /// <summary>Shortens a run-in that would otherwise poke into a neighbouring component.</summary>
    private static double ClearRunIn(End end, Node owner, List<(Node Node, Rectangle Box)> obstacles)
    {
        // The router needs the free point outside the owner's own padding.
        const double minimum = ObstaclePadding + 1;
        var length = Math.Max(end.RunIn, minimum);
        foreach (var (node, box) in obstacles)
        {
            if (node == owner) continue;
            double near, side;
            if (end.Outward.X != 0)
            {
                near = end.Outward.X > 0 ? box.Left - end.Port.X : end.Port.X - box.Right;
                side = Math.Max(box.Bottom - end.Port.Y, end.Port.Y - box.Top);
            }
            else
            {
                near = end.Outward.Y > 0 ? box.Bottom - end.Port.Y : end.Port.Y - box.Top;
                side = Math.Max(box.Left - end.Port.X, end.Port.X - box.Right);
            }

            // Half the gap, because the neighbour may have a run-in coming the other way.
            if (near >= 0 && side < ObstaclePadding)
                length = Math.Min(length, Math.Max(minimum, near / 2));
        }

        return length;
    }

    private static List<Point[]>? RouteAroundObstacles(
        List<Edge> edges, Dictionary<(Edge, bool), Point> starts, IEnumerable<Rectangle> boxes)
    {
        if (edges.Count == 0) return [];

        var shapes = boxes
            .Select(b => new Microsoft.Msagl.Routing.Shape(CurveFactory.CreateRectangle(b.Width, b.Height, b.Center)))
            .ToList();
        var geometries = edges
            .Select(e => new EdgeGeometry
            {
                SourcePort = new FloatingPort(null, starts[(e, true)]),
                TargetPort = new FloatingPort(null, starts[(e, false)]),
            })
            .ToList();

        try
        {
            // The sparse visibility graph is faster but asserts on free points (MSAGL 1.1.12).
            var router = new RectilinearEdgeRouter(shapes, ObstaclePadding, 0, useSparseVisibilityGraph: false);
            // Run-ins that already meet need no route, and the router takes such a line for a loop and fails.
            foreach (var geometry in geometries.Where(g => (g.SourcePort.Location - g.TargetPort.Location).Length > 1e-6))
                router.AddEdgeGeometryToRoute(geometry);
            router.Run();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // MSAGL's router can fail on degenerate obstacle sets; the simple routes still
            // start and end at the right connection points.
            return null;
        }

        return geometries.Select(g => g.Curve is null ? [] : Corners(g.Curve)).ToList();
    }

    private static Point[] Corners(ICurve curve) => curve switch
    {
        Polyline polyline => polyline.ToArray(),
        Curve c => [c.Start, .. c.Segments.Select(s => s.End)],
        _ => [curve.Start, curve.End],
    };

    private static Point[] ThreeLegs(Point a, Point outA, Point b, Point outB)
    {
        bool aFlat = outA.X != 0, bFlat = outB.X != 0;
        if (aFlat && bFlat)
        {
            var x = (a.X + b.X) / 2;
            return [new Point(x, a.Y), new Point(x, b.Y)];
        }

        if (!aFlat && !bFlat)
        {
            var y = (a.Y + b.Y) / 2;
            return [new Point(a.X, y), new Point(b.X, y)];
        }

        return [aFlat ? new Point(b.X, a.Y) : new Point(a.X, b.Y)];
    }

    /// <summary>
    /// Drops repeated points, points in the middle of a straight stretch, and stretches that double
    /// back on themselves. The last happen when two run-ins are longer than the gap between them; one
    /// place on such a line would stand for several places on the pipe.
    /// </summary>
    internal static List<Point> Simplify(IEnumerable<Point> points)
    {
        const double tolerance = 1e-3;
        var result = new List<Point>();
        foreach (var point in points)
        {
            while (result.Count > 1 && OnOneLine(result[^2], result[^1], point))
                result.RemoveAt(result.Count - 1);
            if (result.Count == 0 || (point - result[^1]).Length >= tolerance)
                result.Add(point);
        }

        return result;

        static bool OnOneLine(Point a, Point b, Point c)
        {
            Point before = b - a, after = c - b;
            return Math.Abs(before.X * after.Y - before.Y * after.X) <= tolerance * before.Length * after.Length;
        }
    }

    internal static void SetCurve(Edge edge, List<Point> points)
    {
        var geometry = edge.GeometryEdge.EdgeGeometry;
        if (points.Count < 2)
        {
            var at = points[0];
            points = [at, at + new Point(0.01, 0)];
        }

        // An arrowhead's tip sits on the connection point and the line stops at its base.
        if (geometry.SourceArrowhead is { } atSource)
        {
            atSource.TipPosition = points[0];
            points[0] = Shorten(points[0], points[1], atSource.Length);
        }

        if (geometry.TargetArrowhead is { } atTarget)
        {
            atTarget.TipPosition = points[^1];
            points[^1] = Shorten(points[^1], points[^2], atTarget.Length);
        }

        var curve = new Curve();
        for (var i = 1; i < points.Count; i++)
            curve.AddSegment(new LineSegment(points[i - 1], points[i]));
        geometry.Curve = curve;
    }

    private static Point Shorten(Point tip, Point next, double length)
    {
        var leg = next - tip;
        return tip + leg * Math.Min(length / leg.Length, 0.45);
    }

    /// <summary>The label's rectangle in geometry coordinates, or null when none is drawn.</summary>
    private static Rectangle? LabelBox(Node node)
    {
        if (SymbolPlacement.Of(node) is not { Glyph: not null, LabelWidth: > 0 } placement) return null;
        var (x, y) = placement.LabelOffset;
        var center = node.GeometryNode.Center + new Point(x, -y);
        var half = new Point(placement.LabelWidth / 2, placement.LabelHeight / 2);
        return new Rectangle(center - half, center + half);
    }

    internal static void UpdateBounds(Graph graph)
    {
        var geometry = graph.GeometryGraph;
        geometry.UpdateBoundingBox();
        var box = geometry.BoundingBox;
        foreach (var node in graph.Nodes)
        {
            if (LabelBox(node) is { } label) box.Add(label);
        }

        geometry.BoundingBox = ConstructivePlan.Of(graph)?.StretchFloors(box) ?? box;
    }
}
