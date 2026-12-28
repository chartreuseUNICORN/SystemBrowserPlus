using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;

namespace SbPlus.Core.Symbols;

/// <summary>
/// Moves apart line stretches that were routed on top of each other. MSAGL separates parallel
/// lines itself, except next to a run-in, whose end it treats as fixed; there two different
/// systems could otherwise share one stretch and read as a single line.
/// </summary>
internal static class LineSeparator
{
    private const double Spacing = 6;
    private const double Touching = Spacing - 0.5;
    private const double MinimumLeg = 4;

    /// <summary>How many spacings a line may move to either side, unless there is room made for more.</summary>
    private const int Reach = 4;

    /// <param name="runIns">For each route, the length its first and last leg must keep.</param>
    /// <param name="tracks">How many lines were given room beside each other. Moves reach that far.</param>
    public static void Separate(
        List<List<Point>> routes, IReadOnlyList<(double First, double Last)> runIns, IReadOnlyList<Rectangle> obstacles,
        int tracks = 0)
    {
        // The nearest free place first.
        var shifts = Enumerable.Range(1, Math.Max(Reach, tracks))
            .SelectMany(i => new[] { i * Spacing, -i * Spacing }).ToArray();
        // Moving one line can free the space an earlier one needed, hence the second pass. Where
        // many lines cross over it can take more of them.
        var passes = tracks > 0 ? 6 : 2;
        for (var pass = 0; pass < passes; pass++)
        {
            for (var r = 0; r < routes.Count; r++)
                SeparateRoute(routes, r, runIns[r], obstacles, shifts);
        }
    }

    private static void SeparateRoute(
        List<List<Point>> routes, int r, (double First, double Last) runIns, IReadOnlyList<Rectangle> obstacles,
        double[] shifts)
    {
        var shared = SharedLength(routes, r);
        // The first and last legs end on connection points and cannot move, but moving the leg
        // next to them shortens them.
        for (var leg = 1; leg < routes[r].Count - 2 && shared > 0; leg++)
        {
            var route = routes[r];
            Point a = route[leg], b = route[leg + 1], bestMove = new();
            foreach (var shift in shifts)
            {
                if (!CanShift(route, leg, shift, runIns, obstacles)) continue;
                var move = IsVertical(route, leg) ? new Point(shift, 0) : new Point(0, shift);
                route[leg] = a + move;
                route[leg + 1] = b + move;
                var length = SharedLength(routes, r);
                if (length < shared - 1)
                    (shared, bestMove) = (length, move);
                route[leg] = a;
                route[leg + 1] = b;
            }

            route[leg] = a + bestMove;
            route[leg + 1] = b + bestMove;
        }
    }

    private static bool IsVertical(List<Point> route, int leg) =>
        Math.Abs(route[leg].X - route[leg + 1].X) < Math.Abs(route[leg].Y - route[leg + 1].Y);

    /// <summary>Total length over which a route runs on top of other lines.</summary>
    private static double SharedLength(List<List<Point>> routes, int r)
    {
        var route = routes[r];
        double total = 0;
        for (var o = 0; o < routes.Count; o++)
        {
            var other = routes[o];
            // Lines drawn from one shared connection point are meant to run together.
            if (o == r || SharesEnd(route, other)) continue;
            for (var leg = 0; leg < route.Count - 1; leg++)
            {
                var vertical = IsVertical(route, leg);
                var (at, from, to) = Extent(route, leg, vertical);
                for (var l = 0; l < other.Count - 1; l++)
                {
                    if (IsVertical(other, l) != vertical) continue;
                    var (otherAt, otherFrom, otherTo) = Extent(other, l, vertical);
                    if (Math.Abs(otherAt - at) >= Touching) continue;
                    var common = Math.Min(to, otherTo) - Math.Max(from, otherFrom);
                    if (common > 1) total += common;
                }
            }
        }

        return total;
    }

    private static (double At, double From, double To) Extent(List<Point> route, int leg, bool vertical)
    {
        Point a = route[leg], b = route[leg + 1];
        return vertical
            ? (a.X, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y))
            : (a.Y, Math.Min(a.X, b.X), Math.Max(a.X, b.X));
    }

    private static bool SharesEnd(List<Point> a, List<Point> b) =>
        Near(a[0], b[0]) || Near(a[0], b[^1]) || Near(a[^1], b[0]) || Near(a[^1], b[^1]);

    private static bool Near(Point a, Point b) => (a - b).Length < 0.01;

    /// <summary>The neighbouring legs must keep their direction and nothing may be in the way.</summary>
    private static bool CanShift(
        List<Point> route, int leg, double shift, (double First, double Last) runIns, IReadOnlyList<Rectangle> obstacles)
    {
        var move = IsVertical(route, leg) ? new Point(shift, 0) : new Point(0, shift);
        Point a = route[leg] + move, b = route[leg + 1] + move;
        if (!KeepsDirection(route[leg - 1], route[leg], a, leg == 1 ? runIns.First : MinimumLeg)
            || !KeepsDirection(route[leg + 2], route[leg + 1], b, leg == route.Count - 3 ? runIns.Last : MinimumLeg))
            return false;

        var swept = new Rectangle(route[leg], b);
        swept.Add(a);
        return !obstacles.Any(o => o.Intersects(swept));
    }

    private static bool KeepsDirection(Point anchor, Point before, Point after, double minimum)
    {
        Point was = before - anchor, now = after - anchor;
        return was.X * now.X + was.Y * now.Y > 0 && now.Length >= Math.Min(minimum, was.Length) - 1e-6;
    }
}
