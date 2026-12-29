namespace SbPlus.Core.Symbols.Editing;

/// <summary>Lines shapes up with the first of them, once. Nothing is remembered.</summary>
internal static class SketchAlign
{
    private const string Joined = "These lines are joined in a way that does not allow it. Select fewer of them.";

    /// <exception cref="FormatException">The selected shapes do not suit it.</exception>
    public static SketchDrawing Apply(SketchDrawing drawing, AlignKind kind, IReadOnlyList<int> ids)
    {
        var shapes = ids.Distinct().Select(drawing.Find).Where(s => s is not null).Select(s => s!).ToList();
        var edit = new SketchEdit(drawing);
        switch (kind)
        {
            case AlignKind.Horizontal or AlignKind.Vertical:
                var direction = kind == AlignKind.Horizontal ? (1.0, 0.0) : (0.0, 1.0);
                Turn(edit, Lines(shapes, 1, "Select one or more straight lines."), direction, done: 0);
                break;
            case AlignKind.Parallel or AlignKind.Perpendicular:
                var lines = Lines(shapes, 2, "Select two or more straight lines. The first one stays where it is.");
                var (x, y) = Curve.Of(lines[0])!.Direction(0);
                Turn(edit, lines, kind == AlignKind.Parallel ? (x, y) : (-y, x), done: 1);
                break;
            case AlignKind.EqualLength:
                Equal(edit, shapes);
                break;
            case AlignKind.Tangent:
                if (shapes.Count < 2) throw new FormatException("Select a line and a circle or arc, or two circles. The first one stays where it is.");
                foreach (var shape in shapes.Skip(1)) Touch(edit, shapes[0], edit.Find(shape.Id)!);
                Check(edit, shapes[0]);
                break;
            case AlignKind.Join:
                Join(edit, shapes);
                break;
        }

        return edit.Result();
    }

    private static List<SketchLine> Lines(List<SketchShape> shapes, int count, string message)
    {
        var lines = shapes.OfType<SketchLine>().ToList();
        if (lines.Count < count || lines.Count < shapes.Count) throw new FormatException(message);
        return lines;
    }

    private static void Check(SketchEdit edit, SketchShape first)
    {
        if (edit.Find(first.Id) != first) throw new FormatException("The first one would move along, because the others are joined to it. Select them in another order.");
    }

    /// <summary>Turns lines to a direction or its opposite.</summary>
    /// <param name="done">How many of them stay as they are.</param>
    private static void Turn(SketchEdit edit, List<SketchLine> lines, (double X, double Y) direction, int done)
    {
        for (var i = done; i < lines.Count; i++)
        {
            var line = (SketchLine)edit.Find(lines[i].Id)!;
            var length = Curve.Distance(line.Start, line.End);
            double along = (line.End.X - line.Start.X) * direction.X + (line.End.Y - line.Start.Y) * direction.Y;
            var side = along < 0 ? -1 : 1;
            var (isStartHeld, isEndHeld) = (IsHeld(line.Start), IsHeld(line.End));
            bool isStartJoined = edit.At(line.Start, line.Id).Count > 0, isEndJoined = edit.At(line.End, line.Id).Count > 0;
            if (isStartHeld && isEndHeld)
            {
                // Turning the others may have laid it flat between them, which nobody wants.
                var (x, y) = Curve.Of(lines[i])!.Direction(0);
                if (Math.Abs(x * direction.Y - y * direction.X) > 1e-6) throw new FormatException(Joined);
                continue;
            }

            if (isStartHeld || !isEndHeld && isStartJoined && !isEndJoined) edit.Put(line with { End = From(line.Start, length * side) });
            else if (isEndHeld || isEndJoined && !isStartJoined) edit.Put(line with { Start = From(line.End, -length * side) });
            else
            {
                // With something at both ends, these move as little as they can, so a wall beside it stays upright.
                var half = isStartJoined && isEndJoined && Math.Abs(along) > length / 2 ? along / 2 : length / 2 * side;
                var middle = new SketchPoint((line.Start.X + line.End.X) / 2, (line.Start.Y + line.End.Y) / 2);
                edit.Put(line with { Start = From(middle, -half), End = From(middle, half) });
            }

            bool IsHeld(SketchPoint end) => lines.Take(i).Any(l => edit.At(end, line.Id).Contains(l.Id));
        }

        foreach (var line in lines)
        {
            var (x, y) = Curve.Of(edit.Find(line.Id)!)!.Direction(0);
            var off = done == 1 && line == lines[0] ? 0 : x * direction.Y - y * direction.X;
            if (Math.Abs(off) > 1e-6) throw new FormatException(Joined);
        }

        if (done == 1) Check(edit, lines[0]);

        SketchPoint From(SketchPoint p, double distance) => new(p.X + direction.X * distance, p.Y + direction.Y * distance);
    }

    private static void Equal(SketchEdit edit, List<SketchShape> shapes)
    {
        if (shapes.Count >= 2 && shapes.All(s => s is SketchCircle))
        {
            foreach (var circle in shapes.Skip(1)) edit.Put((SketchCircle)circle with { Radius = ((SketchCircle)shapes[0]).Radius });
            return;
        }

        var lines = Lines(shapes, 2, "Select two or more straight lines, or two or more circles. The first one stays as it is.");
        var length = Curve.Distance(lines[0].Start, lines[0].End);
        for (var i = 1; i < lines.Count; i++)
        {
            var line = (SketchLine)edit.Find(lines[i].Id)!;
            var (x, y) = Curve.Of(line)!.Direction(0);
            var before = lines.Take(i).Select(l => l.Id).ToList();
            bool isStartHeld = edit.At(line.Start, line.Id).Any(before.Contains), isEndHeld = edit.At(line.End, line.Id).Any(before.Contains);
            // The end that is joined to something stays; the start when both are, or none.
            var keepsEnd = !isStartHeld && (isEndHeld || edit.At(line.End, line.Id).Count > 0 && edit.At(line.Start, line.Id).Count == 0);
            edit.Put(keepsEnd
                ? line with { Start = new(line.End.X - x * length, line.End.Y - y * length) }
                : line with { End = new(line.Start.X + x * length, line.Start.Y + y * length) });
        }

        Check(edit, lines[0]);
        if (lines.Any(l => Math.Abs(Curve.Of(edit.Find(l.Id)!)!.Length - length) > 1e-6))
            throw new FormatException(Joined);
    }

    /// <summary>Moves the second shape so that it just touches the first one.</summary>
    private static void Touch(SketchEdit edit, SketchShape first, SketchShape second)
    {
        const string message = "Select a line and a circle or arc, or two circles or arcs. The first one stays where it is.";
        if (Curve.Of(first) is not { } a || Curve.Of(second) is not { } b || a.IsLine && b.IsLine) throw new FormatException(message);
        if (!a.IsLine && !a.IsCircular || !b.IsLine && !b.IsCircular) throw new FormatException("A stretched circle cannot be made to touch something.");

        if (SketchEdit.EndsOf(first) is var (p, q) && SketchEdit.EndsOf(second) is var (r, s))
        {
            // Joined at a corner: round it off there.
            foreach (var (end, t) in new[] { (p, 0.0), (q, 1.0) })
            {
                foreach (var isStart in new[] { true, false })
                {
                    if (Curve.Distance(end, isStart ? r : s) > Curve.Near) continue;
                    var (x, y) = a.Direction(t);
                    // On from the first one, away from it.
                    edit.Put(Leaving(second, isStart, t == 0 ? (-x, -y) : (x, y)));
                    return;
                }
            }
        }

        double dx, dy;
        if (a.IsLine || b.IsLine)
        {
            var (line, round) = a.IsLine ? (a, b) : (b, a);
            var (x, y) = line.Direction(0);
            // From the line to the centre, square to the line.
            var off = (round.Center.Y - line.Start.Y) * x - (round.Center.X - line.Start.X) * y;
            var step = (off < 0 ? -round.Radius : round.Radius) - off;
            if (!b.IsLine) (dx, dy) = (-y * step, x * step);
            else (dx, dy) = (y * step, -x * step);
        }
        else
        {
            var distance = Curve.Distance(a.Center, b.Center);
            if (distance < Curve.Near) throw new FormatException("The two have the same centre. Move one of them first.");
            // One that is inside the other touches it from inside.
            var isInside = distance < Math.Max(a.Radius, b.Radius);
            var wanted = isInside ? Math.Abs(a.Radius - b.Radius) : a.Radius + b.Radius;
            (dx, dy) = ((b.Center.X - a.Center.X) * (wanted / distance - 1), (b.Center.Y - a.Center.Y) * (wanted / distance - 1));
        }

        edit.Move([second.Id], dx, dy);
    }

    /// <summary>A line or arc that leaves one of its ends in a direction.</summary>
    private static SketchShape Leaving(SketchShape shape, bool atStart, (double X, double Y) way)
    {
        if (shape is SketchLine line)
        {
            var length = Curve.Distance(line.Start, line.End);
            return atStart
                ? line with { End = new(line.Start.X + way.X * length, line.Start.Y + way.Y * length) }
                : line with { Start = new(line.End.X + way.X * length, line.End.Y + way.Y * length) };
        }

        var arc = (SketchArc)shape;
        var (p, q) = atStart ? (arc.Start, arc.End) : (arc.End, arc.Start);
        double cx = q.X - p.X, cy = q.Y - p.Y, chord = Math.Sqrt(cx * cx + cy * cy);
        // The angle between the direction and the chord is half of what the arc turns.
        double cross = (way.X * cy - way.Y * cx) / chord, dot = (way.X * cx + way.Y * cy) / chord;
        if (Math.Abs(cross) < 1e-3) throw new FormatException("The arc would become a straight line. Move its other end first.");
        var radius = chord / (2 * Math.Abs(cross));
        // Turning right on screen, seen from this end, is clockwise.
        var isClockwise = cross > 0 == atStart;
        return arc with { RadiusX = radius, RadiusY = radius, Rotation = 0, IsLarge = dot < 0, IsClockwise = isClockwise };
    }

    /// <summary>Moves the nearest end of each shape onto an end of those before it.</summary>
    private static void Join(SketchEdit edit, List<SketchShape> shapes)
    {
        if (shapes.Count < 2 || shapes.Any(s => SketchEdit.EndsOf(s) is null))
            throw new FormatException("Select two or more lines or arcs. The first one stays where it is.");
        for (var i = 1; i < shapes.Count; i++)
        {
            var ends = shapes.Take(i).Select(s => SketchEdit.EndsOf(edit.Find(s.Id))!.Value).SelectMany(e => new[] { e.Start, e.End }).ToList();
            var shape = edit.Find(shapes[i].Id)!;
            var (start, end) = SketchEdit.EndsOf(shape)!.Value;
            var (from, to) = ends.SelectMany(e => new[] { (From: start, To: e), (From: end, To: e) }).MinBy(p => Curve.Distance(p.From, p.To));
            if (Curve.Distance(from, to) <= Curve.Near) continue;
            edit.Put(from == start ? SketchEdit.WithEnds(shape, to, end) : SketchEdit.WithEnds(shape, start, to));
        }

        Check(edit, shapes[0]);
    }
}
