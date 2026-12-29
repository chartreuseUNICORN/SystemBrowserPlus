namespace SbPlus.Core.Symbols.Editing;

/// <summary>Finds what a click near something means.</summary>
internal static class SketchSnap
{
    private const double Tiny = 1e-6;

    public static SnapPoint Find(SketchDrawing drawing, SketchPoint p, SnapOptions options)
    {
        var curves = drawing.Curves.Where(c => options.Except?.Contains(c.Id) != true).Select(c => c.Curve).ToList();
        // Snapping back to where the line starts would leave no line.
        var from = options.From is { } f && Curve.Distance(f, p) > Tiny ? options.From : null;
        var points = options.Points ? PointsOf(curves).Where(s => from is not { } a || Curve.Distance(a, s.At) > Curve.Near).ToList() : [];

        if (options.Points)
        {
            var near = curves.Where(c => c.DistanceTo(p) <= options.Reach).ToList();
            for (var i = 0; i < near.Count; i++)
                for (var k = i + 1; k < near.Count; k++)
                    points.AddRange(Curve.Meetings(near[i], near[k]).Select(m => new SnapPoint(m, SnapKind.Intersection)));
            if (from is { } a) points.RemoveAll(s => Curve.Distance(a, s.At) <= Curve.Near);
            if (Closest(points, p, options.Reach) is { } point) return point;
        }

        if (from is { } start)
        {
            if (options.Points && Closest(curves.SelectMany(c => Square(c, start).Concat(Touching(c, start))), p, options.Reach) is { } square) return square;
            if (options.AngleStep > 0 && OnAngle(curves, points, start, p, options) is { } angle) return angle;
        }

        if (curves.Count > 0 && curves.MinBy(c => c.DistanceTo(p))! is var line && line.DistanceTo(p) <= options.Reach)
        {
            var at = line.At(line.Nearest(p));
            if (options.Grid > 0 && line.IsLine && line.Length > 0
                && OnGrid(line.Start, line.Direction(0), at, options.Grid) is { } even && line.DistanceTo(even) < Tiny) at = even;
            return new SnapPoint(at, SnapKind.OnLine);
        }

        return options.Grid > 0
            ? new SnapPoint(new SketchPoint(Rounded(p.X, options.Grid), Rounded(p.Y, options.Grid)), SnapKind.Grid)
            : new SnapPoint(p, SnapKind.None);
    }

    private static double Rounded(double value, double step) => Math.Round(value / step) * step + 0.0;

    /// <summary>The nearest within reach; of several at one place the first kind counts.</summary>
    private static SnapPoint? Closest(IEnumerable<SnapPoint> points, SketchPoint p, double reach)
    {
        SnapPoint? best = null;
        var nearest = double.MaxValue;
        foreach (var point in points)
        {
            var distance = Curve.Distance(point.At, p);
            if (distance > reach || distance > nearest + Curve.Near) continue;
            if (best is { } b && distance > nearest - Curve.Near && b.Kind <= point.Kind) continue;
            (best, nearest) = (point, distance);
        }

        return best;
    }

    private static IEnumerable<SnapPoint> PointsOf(List<Curve> curves)
    {
        foreach (var curve in curves)
        {
            if (!curve.IsClosed)
            {
                yield return new SnapPoint(curve.Start, SnapKind.End);
                yield return new SnapPoint(curve.End, SnapKind.End);
                yield return new SnapPoint(curve.At(0.5), SnapKind.Middle);
            }

            if (curve.IsLine) continue;
            yield return new SnapPoint(curve.Center, SnapKind.Center);
            foreach (var (_, at) in curve.Quadrants()) yield return new SnapPoint(at, SnapKind.Quadrant);
        }
    }

    /// <summary>Where a line from a point meets this one squarely.</summary>
    private static IEnumerable<SnapPoint> Square(Curve curve, SketchPoint from)
    {
        if (curve.IsLine)
        {
            var (x, y) = curve.Direction(0);
            var along = (from.X - curve.Start.X) * x + (from.Y - curve.Start.Y) * y;
            var foot = new SketchPoint(curve.Start.X + x * along, curve.Start.Y + y * along);
            if (Curve.Distance(foot, from) > Curve.Near && curve.Touches(foot)) yield return new SnapPoint(foot, SnapKind.Perpendicular, from);
        }
        else if (curve.IsCircular && Curve.Distance(from, curve.Center) is var distance && distance > Curve.Near)
        {
            foreach (var side in new[] { 1, -1 })
            {
                var scale = side * curve.Radius / distance;
                var at = new SketchPoint(curve.Center.X + (from.X - curve.Center.X) * scale, curve.Center.Y + (from.Y - curve.Center.Y) * scale);
                if (Curve.Distance(at, from) > Curve.Near && curve.Touches(at)) yield return new SnapPoint(at, SnapKind.Perpendicular, from);
            }
        }
    }

    /// <summary>Where a line from a point just touches a circle.</summary>
    private static IEnumerable<SnapPoint> Touching(Curve curve, SketchPoint from)
    {
        if (!curve.IsCircular) yield break;
        double dx = from.X - curve.Center.X, dy = from.Y - curve.Center.Y, d = Math.Sqrt(dx * dx + dy * dy), r = curve.Radius;
        if (d <= r + Curve.Near) yield break;
        double along = r * r / d, side = r * Math.Sqrt(d * d - r * r) / d;
        foreach (var s in new[] { side, -side })
        {
            var at = new SketchPoint(curve.Center.X + (dx * along - dy * s) / d, curve.Center.Y + (dy * along + dx * s) / d);
            if (curve.Touches(at)) yield return new SnapPoint(at, SnapKind.Tangent, from);
        }
    }

    /// <summary>
    /// On a line from the start at an even angle, or parallel or square to another line. Along it the place is still free, so
    /// it ends on a line it meets, else level with another point, else on the grid.
    /// </summary>
    private static SnapPoint? OnAngle(List<Curve> curves, List<SnapPoint> points, SketchPoint from, SketchPoint p, SnapOptions options)
    {
        var directions = new List<(double X, double Y)>();
        for (var angle = 0.0; angle < 360; angle += options.AngleStep) directions.Add(Curve.CosSin(angle));
        foreach (var (x, y) in curves.Where(c => c.IsLine && c.Length > 0).Select(c => c.Direction(0)).ToList())
            directions.AddRange([(x, y), (-x, -y), (-y, x), (y, -x)]);

        double dx = p.X - from.X, dy = p.Y - from.Y;
        (double X, double Y)? best = null;
        var nearest = options.Reach;
        // Close to the start every place is near one of the angles, so it must also point about that way.
        var widest = Math.Tan(Math.Min(options.AngleStep / 4, 30) * Math.PI / 180);
        foreach (var d in directions)
        {
            double along = dx * d.X + dy * d.Y, off = Math.Abs(dx * d.Y - dy * d.X);
            // An even angle wins over a line that is almost at that angle.
            if (along <= 0 || off > along * widest || off > (best is null ? nearest : nearest - 1e-3)) continue;
            (best, nearest) = (d, off);
        }

        if (best is not var (ux, uy)) return null;
        var length = dx * ux + dy * uy;
        var at = At(length);

        var ray = Curve.Of(new SketchLine(0, from, At(length + 2 * options.Reach)))!;
        var crossings = curves.SelectMany(c => Curve.Meetings(ray, c)).Where(m => m != ray.End && Curve.Distance(m, from) > Curve.Near)
            .Where(m => Curve.Distance(m, p) <= options.Reach).ToList();
        if (crossings.Count > 0)
        {
            // Back on the exact angle, because a meeting can be the end of the other line, a little beside it.
            var meeting = crossings.MinBy(m => Curve.Distance(m, at));
            return new SnapPoint(At((meeting.X - from.X) * ux + (meeting.Y - from.Y) * uy), SnapKind.Angle, from);
        }

        SnapPoint? level = null;
        var closest = options.Reach;
        // Middles and the like would leave little room for the grid.
        foreach (var point in points.Where(s => s.Kind is SnapKind.End or SnapKind.Center))
        {
            foreach (var (along, way) in new[] { (point.At.X - from.X, ux), (point.At.Y - from.Y, uy) })
            {
                if (Math.Abs(way) < Tiny || along / way <= Curve.Near || Math.Abs(along / way - length) >= closest) continue;
                closest = Math.Abs(along / way - length);
                level = new SnapPoint(At(along / way), SnapKind.Angle, point.At);
            }
        }

        if (level is not null) return level;
        if (options.Grid > 0 && OnGrid(from, (ux, uy), at, options.Grid) is { } even && Curve.Distance(even, from) > Curve.Near
            && (even.X - from.X) * ux + (even.Y - from.Y) * uy > 0) at = even;
        return new SnapPoint(at, SnapKind.Angle, from);

        SketchPoint At(double along) => new(from.X + ux * along, from.Y + uy * along);
    }

    /// <summary>The place on a line nearest to another place on it where it crosses the grid, going by the axis it mostly follows.</summary>
    private static SketchPoint OnGrid(SketchPoint start, (double X, double Y) direction, SketchPoint at, double grid)
    {
        var (x, y) = direction;
        if (Math.Abs(x) >= Math.Abs(y))
        {
            var even = Rounded(at.X, grid);
            return new SketchPoint(even, start.Y + y * (even - start.X) / x);
        }
        else
        {
            var even = Rounded(at.Y, grid);
            return new SketchPoint(start.X + x * (even - start.Y) / y, even);
        }
    }
}
