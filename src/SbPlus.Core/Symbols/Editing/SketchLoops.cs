namespace SbPlus.Core.Symbols.Editing;

/// <summary>Finds the closed loops that lines make, also where they cross or end on each other.</summary>
internal static class SketchLoops
{
    private const double Smallest = 0.01;

    /// <summary>How often lines may meet. More takes seconds, in which the window does not answer.</summary>
    private const int MostMeetings = 50_000;

    /// <summary>Part of a curve between two places where others meet it.</summary>
    private sealed record Edge(int Shape, Curve Curve, double From, double To, int Start, int End)
    {
        public double Length => Curve.Length * (To - From);
    }

    /// <summary>The smallest loop around a point, clockwise on screen, or null.</summary>
    /// <exception cref="FormatException">The lines cross too often to search them.</exception>
    public static Loop? Around(IReadOnlyList<(int Id, Curve Curve)> curves, SketchPoint p)
    {
        var edges = Edges(curves);
        // Going out from each corner: the edge, which way, and its direction there.
        var ways = new Dictionary<int, List<(Edge Edge, bool Forward, double Angle)>>();
        foreach (var edge in edges)
        {
            // A little along the edge, so that a line and the arc that leaves it smoothly are told apart.
            var step = Math.Min(0.25, 0.5 / edge.Length) * (edge.To - edge.From);
            Add(edge.Start, edge, true, edge.Curve.At(edge.From), edge.Curve.At(edge.From + step));
            Add(edge.End, edge, false, edge.Curve.At(edge.To), edge.Curve.At(edge.To - step));
        }

        foreach (var way in ways.Values) way.Sort((a, b) => a.Angle.CompareTo(b.Angle));

        (List<EdgePiece> Pieces, double Area)? best = null;
        var seen = new HashSet<(Edge, bool)>();
        foreach (var first in ways.Values.SelectMany(w => w).ToList())
        {
            if (seen.Contains((first.Edge, first.Forward))) continue;
            var pieces = new List<EdgePiece>();
            var polygon = new List<SketchPoint>();
            var (edge, isForward) = (first.Edge, first.Forward);
            while (seen.Add((edge, isForward)))
            {
                var (from, to) = isForward ? (edge.From, edge.To) : (edge.To, edge.From);
                pieces.Add(new EdgePiece(edge.Shape, isForward, edge.Curve.At(from), edge.Curve.At(to)));
                polygon.AddRange(edge.Curve.Points(from, to));
                // The next one round from the way it came keeps the inside on the same hand.
                var out1 = ways[isForward ? edge.End : edge.Start];
                var came = out1.FindIndex(w => ReferenceEquals(w.Edge, edge) && w.Forward != isForward);
                var next = out1[(came + out1.Count - 1) % out1.Count];
                (edge, isForward) = (next.Edge, next.Forward);
            }

            var area = SketchDrawing.Area(polygon);
            // The outside of a group of lines comes out negative.
            if (area > Smallest && (best is null || area < best.Value.Area) && SketchDrawing.Contains(polygon, p)) best = (pieces, area);
        }

        return best is null ? null : new Loop(SketchDrawing.Joined(best.Value.Pieces));

        void Add(int corner, Edge edge, bool isForward, SketchPoint from, SketchPoint to)
        {
            if (!ways.TryGetValue(corner, out var way)) ways[corner] = way = [];
            way.Add((edge, isForward, Math.Atan2(to.Y - from.Y, to.X - from.X)));
        }
    }

    private static List<Edge> Edges(IReadOnlyList<(int Id, Curve Curve)> curves)
    {
        var corners = new List<SketchPoint>();
        // Corners by the square they are in, because there can be tens of thousands.
        const double reach = 2 * Curve.Near;
        var squares = new Dictionary<(long, long), List<int>>();
        var meetings = 0;
        var places = curves.Select(c => new List<double> { 0, 1 }).ToList();
        for (var i = 0; i < curves.Count; i++)
        {
            // A loop needs corners to walk between, also on a circle that nothing meets.
            if (Math.Abs(curves[i].Curve.Turn) > Math.PI) places[i].Add(0.5);
            for (var k = i + 1; k < curves.Count; k++)
            {
                foreach (var meeting in Curve.Meetings(curves[i].Curve, curves[k].Curve))
                {
                    if (++meetings > MostMeetings)
                        throw new FormatException("Too many lines cross in this drawing to find the area. Delete some lines, or fill before drawing them.");
                    places[i].Add(curves[i].Curve.Nearest(meeting));
                    places[k].Add(curves[k].Curve.Nearest(meeting));
                }
            }
        }

        var edges = new List<Edge>();
        var between = new Dictionary<(int, int), List<Edge>>();
        for (var i = 0; i < curves.Count; i++)
        {
            var curve = curves[i].Curve;
            var from = 0.0;
            foreach (var to in places[i].Order())
            {
                int start = CornerAt(curve.At(from)), end = CornerAt(curve.At(to));
                var edge = new Edge(curves[i].Id, curve, from, to, start, end);
                if (start == end && edge.Length < 0.1) continue;
                from = to;
                // Lines on top of each other are one edge.
                var middle = curve.At((edge.From + to) / 2);
                var ends = (Math.Min(start, end), Math.Max(start, end));
                if (!between.TryGetValue(ends, out var others)) between[ends] = others = [];
                if (others.Any(e => Curve.Distance(e.Curve.At((e.From + e.To) / 2), middle) <= reach)) continue;
                others.Add(edge);
                edges.Add(edge);
            }
        }

        // Dead ends are no part of a loop.
        while (true)
        {
            var uses = new int[corners.Count];
            foreach (var edge in edges)
            {
                uses[edge.Start]++;
                uses[edge.End]++;
            }

            if (edges.RemoveAll(e => uses[e.Start] == 1 || uses[e.End] == 1) == 0) return edges;
        }

        int CornerAt(SketchPoint p)
        {
            long column = (long)Math.Floor(p.X / reach), row = (long)Math.Floor(p.Y / reach);
            var found = int.MaxValue;
            for (var x = column - 1; x <= column + 1; x++)
            {
                for (var y = row - 1; y <= row + 1; y++)
                {
                    if (!squares.TryGetValue((x, y), out var near)) continue;
                    foreach (var corner in near)
                        if (corner < found && Curve.Distance(corners[corner], p) <= reach) found = corner;
                }
            }

            if (found < int.MaxValue) return found;
            corners.Add(p);
            if (!squares.TryGetValue((column, row), out var own)) squares[(column, row)] = own = [];
            own.Add(corners.Count - 1);
            return corners.Count - 1;
        }
    }
}
