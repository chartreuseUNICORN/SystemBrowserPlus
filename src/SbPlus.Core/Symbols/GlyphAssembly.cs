using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>One piece of an assembled symbol, with its centre at (X, Y), Y down.</summary>
/// <param name="Prefix">Put before the piece's port names, so repeated pieces stay distinct.</param>
public readonly record struct GlyphPiece(SymbolGlyph Glyph, double X, double Y, string Prefix = "");

/// <summary>
/// Builds one symbol out of several, for equipment whose drawing depends on what is connected:
/// a switchboard is a head plus one repeated piece per circuit, with an outline around them.
/// </summary>
public static class GlyphAssembly
{
    /// <summary>
    /// Combines pieces into an upright symbol. Ports keep their position along their side and
    /// are carried out to the edge of the whole, with a line joining them to the piece.
    /// </summary>
    /// <param name="margin">Space between the pieces and the edge.</param>
    /// <param name="outline">Draws a box along the edge.</param>
    public static SymbolGlyph Combine(IReadOnlyList<GlyphPiece> pieces, double margin = 0, bool outline = false)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        if (pieces.Count == 0) throw new ArgumentException("At least one piece is required.", nameof(pieces));

        var left = pieces.Min(p => p.X - p.Glyph.Width / 2) - margin;
        var right = pieces.Max(p => p.X + p.Glyph.Width / 2) + margin;
        var top = pieces.Min(p => p.Y - p.Glyph.Height / 2) - margin;
        var bottom = pieces.Max(p => p.Y + p.Glyph.Height / 2) + margin;
        double cx = (left + right) / 2, cy = (top + bottom) / 2, hw = (right - left) / 2, hh = (bottom - top) / 2;

        var paths = new List<GlyphPath>();
        var images = new List<GlyphImage>();
        var texts = new List<GlyphText>();
        var ports = new List<GlyphPort>();
        var anchors = new Dictionary<string, (double X, double Y)>();
        if (outline)
        {
            paths.Add(new GlyphPath(
                NumberText.Invariant($"M {-hw} {-hh} L {hw} {-hh} L {hw} {hh} L {-hw} {hh} Z"), GlyphFill.Body));
        }

        foreach (var piece in pieces)
        {
            double dx = piece.X - cx, dy = piece.Y - cy;
            paths.AddRange(piece.Glyph.Paths.Select(p => p with { X = p.X + dx, Y = p.Y + dy }));
            images.AddRange(piece.Glyph.Images.Select(i => i with { X = i.X + dx, Y = i.Y + dy }));
            texts.AddRange(piece.Glyph.Texts.Select(t => t with { X = t.X + dx, Y = t.Y + dy }));
            foreach (var (name, at) in piece.Glyph.Anchors)
                anchors[piece.Prefix + name] = (at.X + dx, at.Y + dy);

            foreach (var port in piece.Glyph.Ports)
            {
                double x = port.X + dx, y = port.Y + dy;
                var (ex, ey) = port.Side switch
                {
                    Side.Left => (-hw, y),
                    Side.Right => (hw, y),
                    Side.Top => (x, -hh),
                    _ => (x, hh),
                };
                if (Math.Abs(ex - x) + Math.Abs(ey - y) > 1e-6)
                    paths.Add(new GlyphPath(NumberText.Invariant($"M {x} {y} L {ex} {ey}")));
                ports.Add(port with { X = ex, Y = ey, Name = port.Name is null ? null : piece.Prefix + port.Name });
            }
        }

        return new SymbolGlyph
        {
            Width = 2 * hw, Height = 2 * hh, CanRotate = false,
            Paths = paths, Images = images, Texts = texts, Ports = ports, Anchors = anchors,
        };
    }
}
