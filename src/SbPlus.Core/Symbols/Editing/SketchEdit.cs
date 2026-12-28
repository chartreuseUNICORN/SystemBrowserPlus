namespace SbPlus.Core.Symbols.Editing;

/// <summary>Collects changes to the shapes of a drawing. Ends that met before a change still meet after it.</summary>
internal sealed class SketchEdit(SketchDrawing drawing)
{
    /// <summary>Shorter lines and smaller circles can neither be seen nor selected.</summary>
    public const double Smallest = 0.1;

    private readonly Dictionary<int, SketchShape> _changed = [];

    public SketchShape? Find(int id) => _changed.TryGetValue(id, out var shape) ? shape : drawing.Find(id);

    /// <exception cref="FormatException">Something would become too small to see.</exception>
    public SketchDrawing Result()
    {
        foreach (var id in _changed.Keys.ToList())
        {
            var old = drawing.Find(id)!;
            if (_changed[id] == old) _changed.Remove(id);
            // One that was that small in the file may stay so.
            else if (SizeOf(_changed[id]) < Math.Min(Smallest, SizeOf(old))) throw new FormatException("That would make a line too short or a circle too small.");
        }

        return drawing.Replace(_changed);
    }

    private static double SizeOf(SketchShape shape) => shape switch
    {
        SketchCircle circle => circle.Radius,
        SketchText => double.MaxValue,
        _ when EndsOf(shape) is var (a, b) => Curve.Distance(a, b),
        _ => 0,
    };

    /// <summary>The two ends of a line or arc; null for other shapes.</summary>
    public static (SketchPoint Start, SketchPoint End)? EndsOf(SketchShape? shape) => shape switch
    {
        SketchLine line => (line.Start, line.End),
        SketchArc arc => (arc.Start, arc.End),
        _ => null,
    };

    /// <summary>Lines and arcs, other than this one, with an end at a point.</summary>
    public List<int> At(SketchPoint p, int except) => drawing.Curves.Where(c => c.Id != except
        && EndsOf(Find(c.Id)) is var (a, b) && (Curve.Distance(a, p) <= Curve.Near || Curve.Distance(b, p) <= Curve.Near)).Select(c => c.Id).ToList();

    /// <summary>Puts shapes in place of those with the same id and takes the ends that meet theirs along.</summary>
    public void Put(params SketchShape[] shapes)
    {
        var moves = new List<(SketchPoint From, SketchPoint To)>();
        foreach (var shape in shapes)
        {
            if (EndsOf(Find(shape.Id)) is not var (a, b) || EndsOf(shape) is not var (c, d)) continue;
            if (a != c) moves.Add((a, c));
            if (b != d) moves.Add((b, d));
        }

        if (moves.Count > 0)
        {
            foreach (var (id, _) in drawing.Curves)
            {
                if (shapes.Any(s => s.Id == id) || Find(id) is not { } other || EndsOf(other) is not var (start, end)) continue;
                var (newStart, newEnd) = (Moved(start), Moved(end));
                if (newStart != start || newEnd != end) _changed[id] = WithEnds(other, newStart, newEnd);
            }
        }

        foreach (var shape in shapes) _changed[shape.Id] = shape;

        SketchPoint Moved(SketchPoint p)
        {
            var near = moves.Where(m => Curve.Distance(m.From, p) <= Curve.Near).ToList();
            return near.Count == 0 ? p : near.MinBy(m => Curve.Distance(m.From, p)).To;
        }
    }

    public void Move(IEnumerable<int> ids, double dx, double dy) =>
        Put(ids.Distinct().Select(Find).Where(s => s is not null).Select(s => Moved(s!, dx, dy)).ToArray());

    public static SketchShape Moved(SketchShape shape, double dx, double dy)
    {
        return shape switch
        {
            SketchLine line => line with { Start = To(line.Start), End = To(line.End) },
            SketchArc arc => arc with { Start = To(arc.Start), End = To(arc.End) },
            SketchCircle circle => circle with { Center = To(circle.Center) },
            SketchText text => text with { At = To(text.At) },
            _ => shape,
        };

        SketchPoint To(SketchPoint p) => new(p.X + dx, p.Y + dy);
    }

    /// <summary>A line or arc between other ends. An arc keeps its shape: it is turned and scaled.</summary>
    public static SketchShape WithEnds(SketchShape shape, SketchPoint start, SketchPoint end)
    {
        if (shape is SketchLine line) return line with { Start = start, End = end };
        if (shape is not SketchArc arc) return shape;
        double ax = arc.End.X - arc.Start.X, ay = arc.End.Y - arc.Start.Y, bx = end.X - start.X, by = end.Y - start.Y;
        // Without the last digits, a moved arc would get another radius.
        if (Math.Abs(ax - bx) < 1e-9 && Math.Abs(ay - by) < 1e-9) return arc with { Start = start, End = end };
        var scale = Math.Sqrt((bx * bx + by * by) / (ax * ax + ay * ay));
        var turned = arc.RadiusX == arc.RadiusY ? 0 : (Math.Atan2(by, bx) - Math.Atan2(ay, ax)) * 180 / Math.PI;
        return arc with { Start = start, End = end, RadiusX = arc.RadiusX * scale, RadiusY = arc.RadiusY * scale, Rotation = arc.Rotation + turned };
    }

    /// <summary>The arc between two points through a third; null when they are in line. Its id is 0.</summary>
    public static SketchArc? ArcThrough(SketchPoint start, SketchPoint end, SketchPoint through)
    {
        double bx = end.X - start.X, by = end.Y - start.Y, cx = through.X - start.X, cy = through.Y - start.Y;
        var cross = bx * cy - by * cx;
        var chord = Math.Sqrt(bx * bx + by * by);
        if (chord < 1e-6 || Math.Abs(cross) / chord < 1e-3 || Curve.Distance(end, through) < 1e-6) return null;
        double b = bx * bx + by * by, c = cx * cx + cy * cy;
        double ux = (cy * b - by * c) / (2 * cross), uy = (bx * c - cx * b) / (2 * cross);
        var radius = Math.Sqrt(ux * ux + uy * uy);
        // The centre is on the same side of the chord as the arc when the arc is more than a half.
        var isLarge = (bx * uy - by * ux) * cross > 0;
        return new SketchArc(0, start, end, radius, radius, 0, isLarge, cross < 0);
    }
}
