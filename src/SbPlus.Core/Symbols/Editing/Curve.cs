namespace SbPlus.Core.Symbols.Editing;

/// <summary>A rectangle in drawing coordinates.</summary>
internal readonly record struct SketchBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public static SketchBox Of(SketchPoint a, SketchPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public SketchBox With(SketchBox other) =>
        new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public bool Contains(SketchPoint p, double margin = 0) =>
        p.X >= Left - margin && p.X <= Right + margin && p.Y >= Top - margin && p.Y <= Bottom + margin;

    public bool Contains(SketchBox b) => b.Left >= Left && b.Right <= Right && b.Top >= Top && b.Bottom <= Bottom;

    /// <summary>Box around all of them, or null when there are none.</summary>
    public static SketchBox? Around(IEnumerable<SketchBox> boxes)
    {
        SketchBox? all = null;
        foreach (var box in boxes) all = all is { } a ? a.With(box) : box;
        return all;
    }
}

/// <summary>
/// The line of a shape as something to measure on: a place on it is a number from 0 at its start to 1 at its end.
/// A circle starts on its left and runs clockwise on screen, as circles in symbol files do.
/// </summary>
internal sealed class Curve
{
    /// <summary>Ends this close are one corner. Symbol files are often written with two decimals.</summary>
    public const double Near = 0.01;

    private const int CirclePieces = 96;

    private readonly double _rx, _ry, _cos = 1, _sin, _from, _turn;

    private Curve(SketchPoint start, SketchPoint end)
    {
        (Start, End) = (start, end);
        Length = Distance(start, end);
    }

    private Curve(SketchPoint start, SketchPoint end, SketchPoint center, double rx, double ry, double degrees, double from, double turn, bool isClosed)
        : this(start, end)
    {
        (IsLine, IsClosed, Center) = (false, isClosed, center);
        (_rx, _ry, _from, _turn) = (rx, ry, from, turn);
        (_cos, _sin) = CosSin(degrees);
        Length = Math.Abs(turn) * (rx + ry) / 2;
    }

    public SketchPoint Start { get; }
    public SketchPoint End { get; }
    public bool IsLine { get; } = true;
    /// <summary>Whether it is a full circle.</summary>
    public bool IsClosed { get; }
    /// <summary>Of an arc or circle.</summary>
    public SketchPoint Center { get; }
    /// <summary>For an ellipse only roughly.</summary>
    public double Length { get; }
    public bool IsCircular => !IsLine && Math.Abs(_rx - _ry) <= 1e-4 * _rx;
    public double Radius => _rx;
    public double RadiusY => _ry;
    /// <summary>How far an arc turns, in radians; negative when it runs counterclockwise on screen.</summary>
    public double Turn => _turn;

    /// <summary>The curve of a shape; null for text.</summary>
    public static Curve? Of(SketchShape shape) => shape switch
    {
        SketchLine line => new Curve(line.Start, line.End),
        SketchCircle circle => OfCircle(circle),
        SketchArc arc => OfArc(arc),
        _ => null,
    };

    private static Curve OfCircle(SketchCircle circle)
    {
        var left = new SketchPoint(circle.Center.X - circle.Radius, circle.Center.Y);
        return new Curve(left, left, circle.Center, circle.Radius, circle.Radius, 0, Math.PI, 2 * Math.PI, true);
    }

    /// <summary>By the conversion to a centre in the SVG specification (B.2.4).</summary>
    private static Curve OfArc(SketchArc arc)
    {
        double rx = Math.Abs(arc.RadiusX), ry = Math.Abs(arc.RadiusY);
        var (a, b) = (arc.Start, arc.End);
        if (rx < 1e-9 || ry < 1e-9 || a == b) return new Curve(a, b);

        var (cos, sin) = CosSin(arc.Rotation);
        double mx = (a.X - b.X) / 2, my = (a.Y - b.Y) / 2;
        double ux = cos * mx + sin * my, uy = cos * my - sin * mx;
        // Radii too small to span the ends grow until they do.
        var size = ux * ux / (rx * rx) + uy * uy / (ry * ry);
        if (size > 1) (rx, ry) = (rx * Math.Sqrt(size), ry * Math.Sqrt(size));

        var below = rx * rx * uy * uy + ry * ry * ux * ux;
        var factor = Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - below) / below)) * (arc.IsLarge == arc.IsClockwise ? -1 : 1);
        double cx = factor * rx * uy / ry, cy = -factor * ry * ux / rx;
        double from = Math.Atan2((uy - cy) / ry, (ux - cx) / rx), turn = Math.Atan2((-uy - cy) / ry, (-ux - cx) / rx) - from;
        if (arc.IsClockwise && turn <= 0) turn += 2 * Math.PI;
        if (!arc.IsClockwise && turn >= 0) turn -= 2 * Math.PI;
        var center = new SketchPoint(cos * cx - sin * cy + (a.X + b.X) / 2, sin * cx + cos * cy + (a.Y + b.Y) / 2);
        return new Curve(a, b, center, rx, ry, arc.Rotation, from, turn, false);
    }

    /// <summary>The place at a number, which for a circle may be outside 0 to 1.</summary>
    public SketchPoint At(double t)
    {
        if (t == 0) return Start;
        if (t == 1) return End;
        return IsLine
            ? new SketchPoint(Start.X + (End.X - Start.X) * t, Start.Y + (End.Y - Start.Y) * t)
            : AtAngle(_from + _turn * t);
    }

    private SketchPoint AtAngle(double angle)
    {
        double x = _rx * Math.Cos(angle), y = _ry * Math.Sin(angle);
        return new SketchPoint(Center.X + _cos * x - _sin * y, Center.Y + _sin * x + _cos * y);
    }

    /// <summary>The number of the place nearest to a point.</summary>
    public double Nearest(SketchPoint p)
    {
        if (IsLine)
        {
            double dx = End.X - Start.X, dy = End.Y - Start.Y, square = dx * dx + dy * dy;
            return square == 0 ? 0 : Math.Clamp(((p.X - Start.X) * dx + (p.Y - Start.Y) * dy) / square, 0, 1);
        }

        var angle = Angle(p);
        if (!IsCircular)
        {
            // The nearest place of an ellipse is not on the line to its centre: look around, then narrow it down.
            var best = Enumerable.Range(0, CirclePieces + 1).Select(i => i / (double)CirclePieces).MinBy(t => Distance(At(t), p));
            for (var step = 1.0 / CirclePieces; step > 1e-9; step /= 2)
                foreach (var t in new[] { Math.Max(0, best - step), Math.Min(1, best + step) })
                    if (Distance(At(t), p) < Distance(At(best), p)) best = t;
            return best;
        }

        return NumberAt(angle) ?? (Distance(p, Start) <= Distance(p, End) ? 0 : 1);
    }

    private double Angle(SketchPoint p)
    {
        double dx = p.X - Center.X, dy = p.Y - Center.Y;
        return Math.Atan2((_cos * dy - _sin * dx) / _ry, (_cos * dx + _sin * dy) / _rx);
    }

    /// <summary>The number of a direction from the centre, or null when the arc does not reach there.</summary>
    private double? NumberAt(double angle)
    {
        var turned = (angle - _from) * Math.Sign(_turn) % (2 * Math.PI);
        if (turned < 0) turned += 2 * Math.PI;
        // Just before the start is the start.
        if (turned > 2 * Math.PI - 1e-9) turned = 0;
        var t = turned / Math.Abs(_turn);
        return t <= 1 ? t : null;
    }

    public double DistanceTo(SketchPoint p) => Distance(At(Nearest(p)), p);

    public bool Touches(SketchPoint p) => DistanceTo(p) <= Near;

    /// <summary>Direction of travel at a place, of length 1.</summary>
    public (double X, double Y) Direction(double t)
    {
        double dx = End.X - Start.X, dy = End.Y - Start.Y;
        if (!IsLine)
        {
            var angle = _from + _turn * t;
            double x = -_rx * Math.Sin(angle) * Math.Sign(_turn), y = _ry * Math.Cos(angle) * Math.Sign(_turn);
            (dx, dy) = (_cos * x - _sin * y, _sin * x + _cos * y);
        }

        var length = Math.Sqrt(dx * dx + dy * dy);
        return length == 0 ? (1, 0) : (dx / length, dy / length);
    }

    public SketchBox Box()
    {
        var box = SketchBox.Of(Start, End);
        if (IsLine) return box;
        // Where an ellipse is widest and highest, if this part of it gets there.
        double wide = Math.Atan2(-_ry * _sin, _rx * _cos), high = Math.Atan2(_ry * _cos, _rx * _sin);
        foreach (var angle in new[] { wide, wide + Math.PI, high, high + Math.PI })
            if (IsClosed || NumberAt(angle) is not null)
                box = box.With(SketchBox.Of(AtAngle(angle), AtAngle(angle)));
        return box;
    }

    /// <summary>Right, bottom, left and top of a circle or circular arc, as far as it gets there, in that order.</summary>
    public IEnumerable<(int Index, SketchPoint At)> Quadrants()
    {
        if (!IsCircular) yield break;
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = i switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
            var at = new SketchPoint(Center.X + x * _rx, Center.Y + y * _rx);
            if (IsClosed || NumberAt(Angle(at)) is not null) yield return (i, at);
        }
    }

    /// <summary>Points along it from one place to another, both included, close enough together to draw it.</summary>
    public List<SketchPoint> Points(double from = 0, double to = 1)
    {
        if (IsLine) return [At(from), At(to)];
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(_turn * (to - from)) / (2 * Math.PI) * CirclePieces));
        return Enumerable.Range(0, count + 1).Select(i => At(i == count ? to : from + (to - from) * i / count)).ToList();
    }

    /// <summary>Whether all of another one runs along this one.</summary>
    public bool Covers(Curve other, double tolerance = Near / 2) =>
        Enumerable.Range(0, 9).All(i => DistanceTo(other.At(i / 8.0)) <= tolerance)
        && (IsClosed || !other.IsClosed);

    /// <summary>Where two of them meet: ends that touch the other one, crossings and touching circles.</summary>
    public static List<SketchPoint> Meetings(Curve a, Curve b)
    {
        var found = new List<SketchPoint>();
        void Add(SketchPoint p)
        {
            if (!found.Any(f => Distance(f, p) <= Near)) found.Add(p);
        }

        if (!Overlap(Grown(a.Box()), b.Box())) return found;
        foreach (var (own, other) in new[] { (a, b), (b, a) })
        {
            if (own.IsClosed) continue;
            foreach (var end in new[] { own.Start, own.End })
                if (other.Touches(end)) Add(end);
        }

        foreach (var p in Crossings(a, b))
            if (a.Touches(p) && b.Touches(p)) Add(p);
        return found;

        static SketchBox Grown(SketchBox box) => new(box.Left - Near, box.Top - Near, box.Right + Near, box.Bottom + Near);
        static bool Overlap(SketchBox p, SketchBox q) =>
            p.Left <= q.Right && q.Left <= p.Right && p.Top <= q.Bottom && q.Top <= p.Bottom;
    }

    /// <summary>Crossings of the endless lines and full ellipses they are part of.</summary>
    private static IEnumerable<SketchPoint> Crossings(Curve a, Curve b)
    {
        if (a.IsLine && b.IsLine) return Crossing(a, b) is { } p ? [p] : [];
        if (a.IsLine) return b.OnLine(a.Start, a.End);
        if (b.IsLine) return a.OnLine(b.Start, b.End);
        return a.IsCircular && b.IsCircular ? OfCircles(a, b) : ByPieces(a, b);
    }

    /// <summary>Where two endless lines cross; null when they are parallel.</summary>
    public static SketchPoint? Crossing(Curve a, Curve b)
    {
        var ((ax, ay), (bx, by)) = (a.Direction(0), b.Direction(0));
        var cross = ax * by - ay * bx;
        if (Math.Abs(cross) < 1e-6) return null;
        var t = ((b.Start.X - a.Start.X) * by - (b.Start.Y - a.Start.Y) * bx) / cross;
        return new SketchPoint(a.Start.X + ax * t, a.Start.Y + ay * t);
    }

    /// <summary>Where the full ellipse meets the endless line through two points.</summary>
    private IEnumerable<SketchPoint> OnLine(SketchPoint p, SketchPoint q)
    {
        // Seen so that the ellipse is a circle of radius 1.
        var ((px, py), (qx, qy)) = (Unit(p), Unit(q));
        double dx = qx - px, dy = qy - py, square = dx * dx + dy * dy;
        if (square < 1e-18) yield break;
        var middle = -(px * dx + py * dy) / square;
        double mx = px + dx * middle, my = py + dy * middle, distance = Math.Sqrt(mx * mx + my * my);
        if (distance > 1 + Near / 2 / Math.Min(_rx, _ry)) yield break;
        var half = Math.Sqrt(Math.Max(0, 1 - distance * distance) / square);
        foreach (var t in half == 0 ? new[] { middle } : [middle - half, middle + half])
            yield return new SketchPoint(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t);

        (double X, double Y) Unit(SketchPoint s)
        {
            double x = s.X - Center.X, y = s.Y - Center.Y;
            return ((_cos * x + _sin * y) / _rx, (_cos * y - _sin * x) / _ry);
        }
    }

    private static IEnumerable<SketchPoint> OfCircles(Curve a, Curve b)
    {
        double dx = b.Center.X - a.Center.X, dy = b.Center.Y - a.Center.Y, d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-9 || d > a._rx + b._rx + Near / 2 || d < Math.Abs(a._rx - b._rx) - Near / 2) yield break;
        var along = (d * d + a._rx * a._rx - b._rx * b._rx) / (2 * d);
        var side = Math.Sqrt(Math.Max(0, a._rx * a._rx - along * along));
        foreach (var s in side == 0 ? new[] { 0.0 } : [side, -side])
            yield return new SketchPoint(a.Center.X + (dx * along - dy * s) / d, a.Center.Y + (dy * along + dx * s) / d);
    }

    /// <summary>For stretched circles: the crossings of their straight pieces, moved onto both curves.</summary>
    private static IEnumerable<SketchPoint> ByPieces(Curve a, Curve b)
    {
        List<SketchPoint> p = a.Points(), q = b.Points();
        for (var i = 1; i < p.Count; i++)
        {
            for (var k = 1; k < q.Count; k++)
            {
                if (Segments(p[i - 1], p[i], q[k - 1], q[k]) is not { } at) continue;
                for (var n = 0; n < 40; n++)
                {
                    var next = a.At(a.Nearest(b.At(b.Nearest(at))));
                    if (Distance(next, at) < 1e-9) break;
                    at = next;
                }

                yield return at;
            }
        }
    }

    /// <summary>Where two pieces cross, ends included.</summary>
    public static SketchPoint? Segments(SketchPoint a, SketchPoint b, SketchPoint c, SketchPoint d)
    {
        double rx = b.X - a.X, ry = b.Y - a.Y, sx = d.X - c.X, sy = d.Y - c.Y, cross = rx * sy - ry * sx;
        if (Math.Abs(cross) < 1e-12) return null;
        double t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / cross, u = ((c.X - a.X) * ry - (c.Y - a.Y) * rx) / cross;
        return t is >= 0 and <= 1 && u is >= 0 and <= 1 ? new SketchPoint(a.X + rx * t, a.Y + ry * t) : null;
    }

    public static double Distance(SketchPoint a, SketchPoint b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Exact for quarter turns, so that a line turned upright is upright.</summary>
    public static (double Cos, double Sin) CosSin(double degrees)
    {
        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        return Math.Abs(cos) < 1e-14 ? (0, Math.Sign(sin)) : Math.Abs(sin) < 1e-14 ? (Math.Sign(cos), 0) : (cos, sin);
    }
}
