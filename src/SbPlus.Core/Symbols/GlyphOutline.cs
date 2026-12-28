using System.Globalization;
using System.Runtime.CompilerServices;

namespace SbPlus.Core.Symbols;

/// <summary>
/// Finds where a line that arrives at the edge of a symbol's box meets what is drawn inside it, so
/// that a line to a round or slanted symbol does not stop short.
/// </summary>
internal static class GlyphOutline
{
    /// <summary>Straight pieces a full circle is divided into.</summary>
    private const int CirclePieces = 72;

    internal readonly record struct Piece(double X1, double Y1, double X2, double Y2);

    /// <summary>Moves a point on the edge of the turned symbol straight inwards onto its outline.</summary>
    public static Attachment Reach(SymbolGlyph glyph, int quarterTurns, Attachment at)
    {
        // Worked out on the unturned symbol, where the edge is the one that ends up on this side.
        double x = at.X, y = at.Y;
        for (var i = 0; i < quarterTurns; i++) (x, y) = (y, -x);
        var side = PortAssigner.Turn(at.Side, (4 - quarterTurns) % 4);
        var (ox, oy) = PortAssigner.Outward(side);
        var upright = side is Side.Left or Side.Right;
        double edge = (upright ? glyph.Width : glyph.Height) / 2, along = upright ? y : x;

        var pieces = Pieces(glyph);
        // Where nothing is drawn behind this place, the nearest place towards the middle that has something,
        // else the nearest one anywhere: the drawing can be off-centre.
        var half = (upright ? glyph.Height : glyph.Width) / 2;
        var places = Enumerable.Range(0, 9).Select(step => along * (1 - step / 8.0))
            .Concat(Enumerable.Range(-16, 33).Select(step => half * step / 16.0).OrderBy(p => Math.Abs(p - along)));
        foreach (var place in places)
        {
            if (Depth(pieces, side, edge, place) is not { } inset) continue;
            var (px, py) = upright ? (ox * (edge - inset), place) : (place, oy * (edge - inset));
            for (var i = 0; i < quarterTurns; i++) (px, py) = (-py, px);
            return new Attachment(px, py, at.Side, inset);
        }

        return at;
    }

    /// <summary>
    /// The part of the box of a turned symbol that is drawn on, from its centre with Y down. A valve
    /// has its actuator on one side only, but a box with the pipe in the middle.
    /// </summary>
    public static (double Left, double Top, double Right, double Bottom) Drawn(SymbolPlacement placement)
    {
        var box = Bounds(placement.Glyph!);
        var (x1, y1) = placement.Rotated(box.Left, box.Top);
        var (x2, y2) = placement.Rotated(box.Right, box.Bottom);
        return (Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
    }

    // Glyphs are shared and never change, and an arc takes many pieces to measure.
    private static readonly ConditionalWeakTable<SymbolGlyph, object> Known = new();

    /// <summary>The same for a symbol that is not turned.</summary>
    public static (double Left, double Top, double Right, double Bottom) Bounds(SymbolGlyph glyph)
    {
        return ((double, double, double, double))Known.GetValue(glyph, Measure);

        static object Measure(SymbolGlyph glyph)
        {
            var pieces = Pieces(glyph);
            if (pieces.Count == 0) return (-glyph.Width / 2, -glyph.Height / 2, glyph.Width / 2, glyph.Height / 2);
            return (pieces.Min(p => Math.Min(p.X1, p.X2)), pieces.Min(p => Math.Min(p.Y1, p.Y2)),
                pieces.Max(p => Math.Max(p.X1, p.X2)), pieces.Max(p => Math.Max(p.Y1, p.Y2)));
        }
    }

    /// <summary>Distance from the edge to the first thing drawn, or null when there is nothing.</summary>
    private static double? Depth(List<Piece> pieces, Side side, double edge, double along)
    {
        double? nearest = null;
        foreach (var p in pieces)
        {
            // "Out" runs towards the edge the line comes from, "cross" along it.
            var (out1, cross1, out2, cross2) = side switch
            {
                Side.Right => (p.X1, p.Y1, p.X2, p.Y2),
                Side.Left => (-p.X1, p.Y1, -p.X2, p.Y2),
                Side.Bottom => (p.Y1, p.X1, p.Y2, p.X2),
                _ => (-p.Y1, p.X1, -p.Y2, p.X2),
            };
            const double tolerance = 1e-6;
            if (along < Math.Min(cross1, cross2) - tolerance || along > Math.Max(cross1, cross2) + tolerance) continue;
            var reach = Math.Abs(cross2 - cross1) < tolerance
                ? Math.Max(out1, out2)
                : out1 + (out2 - out1) * Math.Clamp((along - cross1) / (cross2 - cross1), 0, 1);
            var depth = Math.Max(0, edge - reach);
            if (nearest is null || depth < nearest) nearest = depth;
        }

        return nearest;
    }

    private static List<Piece> Pieces(SymbolGlyph glyph)
    {
        var result = new List<Piece>();
        if (glyph.Outline is { } outline)
        {
            AddPath(result, outline, 0, 0);
            return result;
        }

        foreach (var path in glyph.Paths) AddPath(result, path.Data, path.X, path.Y);
        AddImages(result, glyph);
        return result;
    }

    internal static void AddImages(List<Piece> result, SymbolGlyph glyph)
    {
        foreach (var image in glyph.Images)
        {
            double left = image.X - image.Width / 2, right = image.X + image.Width / 2;
            double top = image.Y - image.Height / 2, bottom = image.Y + image.Height / 2;
            result.Add(new Piece(left, top, right, top));
            result.Add(new Piece(right, top, right, bottom));
            result.Add(new Piece(right, bottom, left, bottom));
            result.Add(new Piece(left, bottom, left, top));
        }
    }

    internal static void AddPath(List<Piece> result, string data, double dx, double dy)
    {
        var words = data.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        double x = 0, y = 0, startX = 0, startY = 0;
        for (var i = 0; i < words.Length;)
        {
            switch (words[i])
            {
                case "M":
                    (x, y) = (Number(i + 1) + dx, Number(i + 2) + dy);
                    (startX, startY) = (x, y);
                    i += 3;
                    break;
                case "L":
                    LineTo(Number(i + 1) + dx, Number(i + 2) + dy);
                    i += 3;
                    break;
                case "A":
                    foreach (var (px, py) in Arc(x, y, Number(i + 1), Number(i + 2), Number(i + 3),
                                 words[i + 4] == "1", words[i + 5] == "1", Number(i + 6) + dx, Number(i + 7) + dy))
                        LineTo(px, py);
                    i += 8;
                    break;
                default: // Z
                    LineTo(startX, startY);
                    i++;
                    break;
            }
        }

        void LineTo(double toX, double toY)
        {
            result.Add(new Piece(x, y, toX, toY));
            (x, y) = (toX, toY);
        }

        double Number(int at) => double.Parse(words[at], CultureInfo.InvariantCulture);
    }

    /// <summary>Points along an SVG arc, by the conversion to a centre in the SVG specification (B.2.4).</summary>
    private static IEnumerable<(double X, double Y)> Arc(
        double x1, double y1, double rx, double ry, double degrees, bool large, bool sweep, double x2, double y2)
    {
        (rx, ry) = (Math.Abs(rx), Math.Abs(ry));
        if (rx < 1e-9 || ry < 1e-9 || (x1 == x2 && y1 == y2))
        {
            yield return (x2, y2);
            yield break;
        }

        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        double mx = (x1 - x2) / 2, my = (y1 - y2) / 2;
        double ux = cos * mx + sin * my, uy = cos * my - sin * mx;
        // Radii too small to span the ends grow until they do.
        var size = ux * ux / (rx * rx) + uy * uy / (ry * ry);
        if (size > 1) (rx, ry) = (rx * Math.Sqrt(size), ry * Math.Sqrt(size));

        var below = rx * rx * uy * uy + ry * ry * ux * ux;
        var factor = Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - below) / below)) * (large == sweep ? -1 : 1);
        double cx = factor * rx * uy / ry, cy = -factor * ry * ux / rx;
        double from = Math.Atan2((uy - cy) / ry, (ux - cx) / rx), turn = Math.Atan2((-uy - cy) / ry, (-ux - cx) / rx) - from;
        if (sweep && turn < 0) turn += 2 * Math.PI;
        if (!sweep && turn > 0) turn -= 2 * Math.PI;

        double midX = cos * cx - sin * cy + (x1 + x2) / 2, midY = sin * cx + cos * cy + (y1 + y2) / 2;
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn) / (2 * Math.PI) * CirclePieces));
        for (var i = 1; i < count; i++)
        {
            var angle = from + turn * i / count;
            double px = rx * Math.Cos(angle), py = ry * Math.Sin(angle);
            yield return (cos * px - sin * py + midX, sin * px + cos * py + midY);
        }

        yield return (x2, y2);
    }
}
