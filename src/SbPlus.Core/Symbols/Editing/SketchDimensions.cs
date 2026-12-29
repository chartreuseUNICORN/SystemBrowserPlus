namespace SbPlus.Core.Symbols.Editing;

/// <summary>Measures a drawing, and changes it so that a measurement gets another value.</summary>
/// <param name="fixtures">Room taken by pictures and connection points, in drawing coordinates.</param>
internal sealed class SketchDimensions(SketchDrawing drawing, IReadOnlyList<SketchBox> fixtures)
{
    /// <summary>Lines less than this far off, as a sine, count as parallel, level or upright.</summary>
    public const double Parallel = 1e-4;

    /// <summary>Everything drawn but texts, whose size depends on the component; null when there is nothing.</summary>
    public SketchBox? Box => BoxWithout([]);

    private SketchBox? BoxWithout(IReadOnlyList<int> shapes) =>
        SketchBox.Around([.. fixtures, .. drawing.Curves.Where(c => !shapes.Contains(c.Id)).Select(c => c.Curve.Box())]);

    public IReadOnlyList<SketchDimension> Of(IReadOnlyList<int> selected)
    {
        var shapes = selected.Distinct().Select(drawing.Find).Where(s => s is not null).Select(s => s!).ToList();
        return shapes switch
        {
            [] => Whole().ToList(),
            [SketchLine line] => OfLine(line).ToList(),
            [var shape] => OfPlace(shape).ToList(),
            [var first, var second] => Between(first, second) is { } between ? [between] : [],
            _ => [],
        };
    }

    private IEnumerable<SketchDimension> Whole()
    {
        if (Box is not { } box) yield break;
        var all = drawing.Shapes.Select(s => s.Id).ToList();
        if (box.Width > Curve.Near)
            yield return new SketchDimension(DimensionKind.Width, box.Width, new(box.Left, box.Bottom), new(box.Right, box.Bottom), null, all);
        if (box.Height > Curve.Near)
            yield return new SketchDimension(DimensionKind.Height, box.Height, new(box.Right, box.Top), new(box.Right, box.Bottom), null, all);
    }

    private IEnumerable<SketchDimension> OfLine(SketchLine line)
    {
        var curve = Curve.Of(line)!;
        if (curve.Length < 1e-6) yield break;
        yield return new SketchDimension(DimensionKind.Length, curve.Length, line.Start, line.End, null, [line.Id]);

        var angle = AngleOf(curve);
        // Measured at the end from which the line goes up on the screen.
        var (corner, other) = curve.Direction(0) is var (dx, dy) && (dy > 1e-9 || Math.Abs(dy) <= 1e-9 && dx < 0) ? (line.End, line.Start) : (line.Start, line.End);
        yield return new SketchDimension(DimensionKind.Angle, angle, new(corner.X + curve.Length, corner.Y), other, corner, [line.Id]);

        var (ux, uy) = curve.Direction(0);
        var middle = curve.At(0.5);
        foreach (var side in new[] { -1, 1 })
        {
            double nx = -uy * side, ny = ux * side;
            (double Offset, SketchDimension Dimension)? best = null;
            foreach (var (id, neighbour) in drawing.Curves)
            {
                if (id == line.Id || !neighbour.IsLine || neighbour.Length < 1e-6 || !IsParallel(curve, neighbour) || Meet(curve, neighbour)) continue;
                var offset = (neighbour.At(0.5).X - middle.X) * nx + (neighbour.At(0.5).Y - middle.Y) * ny;
                if (offset <= Curve.Near || offset >= best?.Offset) continue;
                // Only where they are beside each other can the distance be shown.
                double a = Along(neighbour.Start), b = Along(neighbour.End);
                double low = Math.Max(0, Math.Min(a, b)), high = Math.Min(curve.Length, Math.Max(a, b));
                if (high - low <= Curve.Near) continue;
                var from = curve.At((low + high) / 2 / curve.Length);
                best = (offset, new SketchDimension(DimensionKind.Distance, offset, from, new(from.X + nx * offset, from.Y + ny * offset), null, [line.Id], id));
            }

            if (best is { } found) yield return found.Dimension;
            else if ((Math.Abs(ux) < Parallel || Math.Abs(uy) < Parallel) && EdgeDistance(line.Id, middle, nx, ny) is { } edge)
                yield return new SketchDimension(DimensionKind.Distance, edge, middle, Beside(middle, nx, ny, edge), null, [line.Id]);
        }

        double Along(SketchPoint p) => (p.X - line.Start.X) * ux + (p.Y - line.Start.Y) * uy;
    }

    /// <summary>Of an arc, circle or text.</summary>
    private IEnumerable<SketchDimension> OfPlace(SketchShape shape)
    {
        var curve = Curve.Of(shape);
        if (curve is { IsLine: true }) yield break;
        var center = PlaceOf(shape);
        if (curve is { IsCircular: true })
            yield return new SketchDimension(DimensionKind.Radius, curve.Radius, center, curve.At(shape is SketchCircle ? 0.625 : 0.5), center, [shape.Id]);

        // To the left or right, then up or down: the nearest line it is beside, else the left or top edge.
        foreach (var isLevel in new[] { true, false })
        {
            SketchDimension? best = null;
            foreach (var (id, line) in drawing.Curves)
            {
                if (id == shape.Id || !line.IsLine || curve is not null && Meet(curve, line)) continue;
                var (dx, dy) = line.Direction(0);
                if (Math.Abs(isLevel ? dx : dy) >= Parallel) continue;
                var box = line.Box();
                if (isLevel ? center.Y < box.Top || center.Y > box.Bottom : center.X < box.Left || center.X > box.Right) continue;
                var offset = isLevel ? line.At(0.5).X - center.X : line.At(0.5).Y - center.Y;
                if (Math.Abs(offset) <= Curve.Near || Math.Abs(offset) >= best?.Value) continue;
                var to = isLevel ? new SketchPoint(center.X + offset, center.Y) : new SketchPoint(center.X, center.Y + offset);
                best = new SketchDimension(DimensionKind.Distance, Math.Abs(offset), center, to, null, [shape.Id], id);
            }

            var (nx, ny) = isLevel ? (-1.0, 0.0) : (0.0, -1.0);
            if (best is not null) yield return best;
            else if (EdgeDistance(shape.Id, center, nx, ny) is { } edge)
                yield return new SketchDimension(DimensionKind.Distance, edge, center, Beside(center, nx, ny, edge), null, [shape.Id]);
        }
    }

    /// <summary>Between two shapes. The second one is the one that moves.</summary>
    private SketchDimension? Between(SketchShape first, SketchShape second)
    {
        if (Curve.Of(first) is { IsLine: true } a && Curve.Of(second) is { IsLine: true } b && !IsParallel(a, b))
        {
            if (a.Length < 1e-6 || b.Length < 1e-6) return null;
            var (corner, from, to) = Legs(a, b);
            return new SketchDimension(DimensionKind.Angle, AngleBetween(corner, from, to), from, to, corner, [second.Id], first.Id);
        }

        SketchPoint p = PlaceOf(first), q = PlaceOf(second);
        double dx = p.X - q.X, dy = p.Y - q.Y, length = Math.Sqrt(dx * dx + dy * dy);
        // Square to the line among them, else from centre to centre.
        if ((Curve.Of(first) is { IsLine: true } one ? one : Curve.Of(second) is { IsLine: true } two ? two : null) is { } line)
        {
            var (ux, uy) = line.Direction(0);
            length = dy * ux - dx * uy;
            (dx, dy) = (-uy * length, ux * length);
            length = Math.Abs(length);
        }

        // Lines that meet would be pulled along, and then the distance would change again.
        if (length <= Curve.Near || Curve.Of(first) is { } c1 && Curve.Of(second) is { } c2 && Meet(c1, c2)) return null;
        return new SketchDimension(DimensionKind.Distance, length, q, new(q.X + dx, q.Y + dy), null, [second.Id], first.Id);
    }

    // ------------------------------------------------------------ changing

    /// <exception cref="FormatException">The value cannot be reached.</exception>
    public SketchDrawing Set(SketchDimension dimension, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new FormatException("This is not a number.");
        if (dimension.Kind != DimensionKind.Angle && value <= 0) throw new FormatException("Type a length greater than 0.");
        if (dimension.Shapes.Count == 0 || drawing.Find(dimension.Shapes[0]) is not { } shape
            || dimension.Reference is { } id && drawing.Find(id) is null) throw new FormatException("What was measured is no longer there.");

        var edit = new SketchEdit(drawing);
        switch (dimension.Kind)
        {
            case DimensionKind.Length when shape is SketchLine line:
                var (dx, dy) = Curve.Of(line)!.Direction(0);
                edit.Put(line with { End = new(line.Start.X + dx * value, line.Start.Y + dy * value) });
                break;
            case DimensionKind.Angle when shape is SketchLine line && dimension.Reference is null:
                edit.Put(Turned(line, value));
                break;
            case DimensionKind.Angle when shape is SketchLine line && drawing.Find(dimension.Reference!.Value) is SketchLine other:
                return Turned(line, other, value);
            case DimensionKind.Radius when shape is SketchCircle circle:
                edit.Put(circle with { Radius = value });
                break;
            case DimensionKind.Radius when shape is SketchArc arc:
                edit.Put(WithRadius(arc, value));
                break;
            case DimensionKind.Distance:
                return MovedTo(shape, dimension, value);
            default:
                throw new FormatException("This cannot be set.");
        }

        return edit.Result();
    }

    private static SketchLine Turned(SketchLine line, double degrees)
    {
        if (degrees is < 0 or >= 180) throw new FormatException("Type an angle from 0 up to, but not including, 180.");
        var curve = Curve.Of(line)!;
        var (cos, sin) = Curve.CosSin(degrees);
        var (dx, dy) = curve.Direction(0);
        // Whichever way is the shorter turn; from flat to upright, up.
        var along = dx * cos - dy * sin;
        var side = Math.Abs(along) < 1e-9 ? (dx > 0 || dx == 0 && dy < 0 ? 1 : -1) : Math.Sign(along);
        return line with { End = new(line.Start.X + cos * curve.Length * side, line.Start.Y - sin * curve.Length * side) };
    }

    private SketchDrawing Turned(SketchLine line, SketchLine reference, double degrees)
    {
        if (degrees is <= 0 or >= 180) throw new FormatException("Type an angle between 0 and 180.");
        Curve fixedLine = Curve.Of(reference)!, curve = Curve.Of(line)!;
        if (IsParallel(fixedLine, curve)) throw new FormatException("The two lines are parallel now, so there is no corner to turn around.");
        var (corner, from, to) = Legs(fixedLine, curve);
        double ax = from.X - corner.X, ay = from.Y - corner.Y, bx = to.X - corner.X, by = to.Y - corner.Y;
        var (cos, sin) = Curve.CosSin(degrees * Math.Sign(ax * by - ay * bx));
        var length = Math.Sqrt(ax * ax + ay * ay);
        double ux = (ax * cos - ay * sin) / length, uy = (ax * sin + ay * cos) / length;

        // Around its own near end, which may be joined to something; else around the place where the two would cross.
        var isEndFar = to == line.End;
        var near = isEndFar ? line.Start : line.End;
        double far = Curve.Distance(corner, to), behind = (near.X - corner.X) * bx + (near.Y - corner.Y) * by;
        var nearAt = Curve.Distance(corner, near) * Math.Sign(behind);
        foreach (var (a, b) in new[]
                 {
                     (near, new SketchPoint(near.X + ux * curve.Length, near.Y + uy * curve.Length)),
                     (new SketchPoint(corner.X + ux * nearAt, corner.Y + uy * nearAt), new SketchPoint(corner.X + ux * far, corner.Y + uy * far)),
                 })
        {
            var edit = new SketchEdit(drawing);
            edit.Put(isEndFar ? line with { Start = a, End = b } : line with { Start = b, End = a });
            if (edit.Find(reference.Id) != reference) continue;
            var (c, f, t) = Legs(fixedLine, Curve.Of(edit.Find(line.Id)!)!);
            if (Math.Abs(AngleBetween(c, f, t) - degrees) < 1e-6) return edit.Result();
        }

        throw new FormatException("The lines cannot get this angle, because other lines hold them.");
    }

    /// <summary>An arc that meets others keeps its ends, so that corners stay closed; a loose one keeps its centre.</summary>
    private SketchArc WithRadius(SketchArc arc, double radius)
    {
        var edit = new SketchEdit(drawing);
        var curve = Curve.Of(arc)!;
        if (!curve.IsCircular) throw new FormatException("A stretched arc has no single radius.");
        if (edit.At(arc.Start, arc.Id).Count == 0 && edit.At(arc.End, arc.Id).Count == 0)
            return arc with { Start = Out(arc.Start), End = Out(arc.End), RadiusX = radius, RadiusY = radius };
        if (radius < Curve.Distance(arc.Start, arc.End) / 2 - 1e-6)
            throw new FormatException("The ends of this arc are too far apart for so small a radius.");
        return arc with { RadiusX = radius, RadiusY = radius };

        SketchPoint Out(SketchPoint p) =>
            new(curve.Center.X + (p.X - curve.Center.X) * radius / curve.Radius, curve.Center.Y + (p.Y - curve.Center.Y) * radius / curve.Radius);
    }

    private SketchDrawing MovedTo(SketchShape shape, SketchDimension dimension, double value)
    {
        double ux = dimension.From.X - dimension.To.X, uy = dimension.From.Y - dimension.To.Y, length = Math.Sqrt(ux * ux + uy * uy);
        if (length < 1e-9) throw new FormatException("There is no distance to change.");
        (ux, uy) = (ux / length, uy / length);
        if (Measured(drawing, fixtures) is not { } now) throw new FormatException("What was measured is no longer there.");
        var edit = new SketchEdit(drawing);
        edit.Move([shape.Id], ux * (value - now), uy * (value - now));
        var result = edit.Result();
        if (dimension.Reference is { } id && result.Find(id) != drawing.Find(id) || Measured(result, fixtures) is not { } then || Math.Abs(then - value) > 1e-6)
            throw new FormatException("The distance cannot be set, because lines that are joined to it would move along.");
        return result;

        double? Measured(SketchDrawing d, IReadOnlyList<SketchBox> fixedBoxes)
        {
            var p = PlaceOf(d.Find(shape.Id)!);
            if (dimension.Reference is { } other)
            {
                var q = PlaceOf(d.Find(other)!);
                return (p.X - q.X) * ux + (p.Y - q.Y) * uy;
            }

            return new SketchDimensions(d, fixedBoxes).EdgeDistance(shape.Id, p, -ux, -uy, atLeast: double.MinValue);
        }
    }

    // ------------------------------------------------------------ measuring

    /// <summary>
    /// How far the edge of the rest of the drawing is in a direction along an axis. The shape itself does not count: an edge
    /// that moves with it would be nothing to measure to.
    /// </summary>
    private double? EdgeDistance(int shape, SketchPoint p, double nx, double ny, double atLeast = Curve.Near)
    {
        if (BoxWithout([shape]) is not { } box) return null;
        var distance = Math.Abs(nx) > Math.Abs(ny) ? (nx < 0 ? p.X - box.Left : box.Right - p.X) : ny < 0 ? p.Y - box.Top : box.Bottom - p.Y;
        return distance > atLeast ? distance : null;
    }

    private static SketchPoint Beside(SketchPoint p, double nx, double ny, double distance) =>
        Math.Abs(nx) > Math.Abs(ny) ? new(p.X + Math.Sign(nx) * distance, p.Y) : new(p.X, p.Y + Math.Sign(ny) * distance);

    /// <summary>Middle of a line, else the centre.</summary>
    private static SketchPoint PlaceOf(SketchShape shape) => shape switch
    {
        SketchText text => text.At,
        SketchCircle circle => circle.Center,
        SketchLine line => Curve.Of(line)!.At(0.5),
        _ => Curve.Of(shape)! is { IsLine: false } arc ? arc.Center : Curve.Of(shape)!.At(0.5),
    };

    public static bool IsParallel(Curve a, Curve b)
    {
        var ((ax, ay), (bx, by)) = (a.Direction(0), b.Direction(0));
        return Math.Abs(ax * by - ay * bx) < Parallel;
    }

    private static bool Meet(Curve a, Curve b) =>
        !a.IsClosed && !b.IsClosed && new[] { a.Start, a.End }.Any(p => Curve.Distance(p, b.Start) <= Curve.Near || Curve.Distance(p, b.End) <= Curve.Near);

    /// <summary>In degrees from the horizontal, counterclockwise on screen, from 0 up to 180.</summary>
    private static double AngleOf(Curve line)
    {
        var (dx, dy) = line.Direction(0);
        var angle = Math.Atan2(-dy, dx) * 180 / Math.PI;
        if (angle < 0) angle += 180;
        return angle > 180 - 1e-7 ? 0 : angle + 0.0; // Not -0.
    }

    /// <summary>Where two lines cross or would cross, and the far end of each from there.</summary>
    private static (SketchPoint Corner, SketchPoint From, SketchPoint To) Legs(Curve a, Curve b)
    {
        var corner = Curve.Crossing(a, b)!.Value;
        return (corner, Far(a), Far(b));

        SketchPoint Far(Curve line) => Curve.Distance(corner, line.Start) > Curve.Distance(corner, line.End) + 1e-9 ? line.Start : line.End;
    }

    private static double AngleBetween(SketchPoint corner, SketchPoint from, SketchPoint to)
    {
        double ax = from.X - corner.X, ay = from.Y - corner.Y, bx = to.X - corner.X, by = to.Y - corner.Y;
        return Math.Atan2(Math.Abs(ax * by - ay * bx), ax * bx + ay * by) * 180 / Math.PI;
    }
}
