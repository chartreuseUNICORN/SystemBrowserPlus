using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;

namespace SbPlus.Core.Editing;

/// <summary><paramref name="Fraction"/> is by drawn length, from the edge's source to its target.</summary>
public sealed record EdgeHit(Edge Edge, double Fraction, Point Point);

/// <summary>Finds the drawn line under a point. The viewer's own hit test follows mouse moves, which
/// stop during a drag and drop.</summary>
public static class EdgeHitTester
{
    public static EdgeHit? Nearest(Graph graph, Point point, double tolerance)
    {
        (EdgeHit Hit, double Distance)? best = null;
        foreach (var candidate in Within(graph, point, tolerance))
        {
            if (best is null || candidate.Distance <= best.Value.Distance)
                best = candidate;
        }

        return best?.Hit;
    }

    /// <summary>The nearest line and every line drawn on top of it there, nearest first. Lines that
    /// leave one connection point run together, so one spot can stand for several of them.</summary>
    public static IReadOnlyList<EdgeHit> AllNearest(Graph graph, Point point, double tolerance)
    {
        const double SameLine = 0.5;
        var hits = Within(graph, point, tolerance).OrderBy(c => c.Distance).ToList();
        return hits.Where(c => c.Distance <= hits[0].Distance + SameLine).Select(c => c.Hit).ToList();
    }

    private static IEnumerable<(EdgeHit Hit, double Distance)> Within(Graph graph, Point point, double tolerance)
    {
        foreach (var edge in graph.Edges)
        {
            if (edge.GeometryEdge?.Curve is not { } curve)
                continue;

            var box = curve.BoundingBox;
            if (point.X < box.Left - tolerance || point.X > box.Right + tolerance
                || point.Y < box.Bottom - tolerance || point.Y > box.Top + tolerance)
                continue;

            var parameter = curve.ClosestParameter(point);
            var onCurve = curve[parameter];
            var distance = (onCurve - point).Length;
            if (distance > tolerance)
                continue;

            var before = Length(curve, curve.ParStart, parameter);
            var length = before + Length(curve, parameter, curve.ParEnd);
            var fraction = length > 0 ? before / length : 0.5;
            yield return (new EdgeHit(edge, Math.Clamp(fraction, 0.0, 1.0), onCurve), distance);
        }
    }

    // Measured here because MSAGL's Polyline does not implement LengthPartial. Corners of polylines
    // and composite curves fall on whole parameters, so sampling from there cuts none of them.
    private static double Length(ICurve curve, double from, double to)
    {
        const int StepsPerUnit = 16;
        var length = 0.0;
        var previous = curve[from];
        for (var step = Math.Floor(from * StepsPerUnit) + 1; step / StepsPerUnit < to; step++)
        {
            var next = curve[step / StepsPerUnit];
            length += (next - previous).Length;
            previous = next;
        }

        return length + (curve[to] - previous).Length;
    }
}
