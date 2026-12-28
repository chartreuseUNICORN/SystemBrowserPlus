using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

/// <summary>Paints a symbol on a grid of points, to compare what two of them look like whatever their paths say.</summary>
internal static class PaintedSymbol
{
    private const double HalfLine = 0.35;

    /// <param name="moved">Where the centre of the second symbol is on the first one.</param>
    public static void AssertSame(SymbolGlyph expected, SymbolGlyph actual, SketchPoint moved = default, string name = "")
    {
        var (first, second) = (Layers(expected, default), Layers(actual, moved));
        var pieces = first.Concat(second).SelectMany(l => l.Loops).SelectMany(l => l).ToList();
        double left = pieces.Min(p => Math.Min(p.X1, p.X2)) - 1, right = pieces.Max(p => Math.Max(p.X1, p.X2)) + 1;
        double top = pieces.Min(p => Math.Min(p.Y1, p.Y2)) - 1, bottom = pieces.Max(p => Math.Max(p.Y1, p.Y2)) + 1;
        const int steps = 61; // An odd number of steps, so that few points fall on a line.
        for (var i = 0; i <= steps; i++)
        {
            for (var k = 0; k <= steps; k++)
            {
                double x = left + (right - left) * i / steps, y = top + (bottom - top) * k / steps;
                char[] a = ColorsAt(first, x, y), b = ColorsAt(second, x, y);
                foreach (var rule in new[] { 0, 2 })
                {
                    // Where something ends is too close to call, because files round.
                    if (a[rule] == a[rule + 1] && b[rule] == b[rule + 1])
                        Assert.True(a[rule] == b[rule], $"{name} at {x:0.##}, {y:0.##}: '{a[rule]}' became '{b[rule]}'\n{Data(expected)}\n{Data(actual)}");
                }
            }
        }
    }

    public static string Data(SymbolGlyph glyph) => string.Join(" | ", glyph.Paths.Select(p => $"{p.Fill}: {p.Data}"));

    /// <summary>'s' for the line colour, 'b' for the fill colour, ' ' for paper.</summary>
    public static char ColorAt(SymbolGlyph glyph, double x, double y) => ColorsAt(Layers(glyph, default), x, y)[0];

    private static List<(GlyphFill Fill, List<List<GlyphOutline.Piece>> Loops)> Layers(SymbolGlyph glyph, SketchPoint at) => glyph.Paths.Select(path =>
        (path.Fill, path.Data.Split('M').Where(d => d.Trim().Length > 0).Select(d =>
        {
            var pieces = new List<GlyphOutline.Piece>();
            GlyphOutline.AddPath(pieces, "M" + d, path.X + at.X, path.Y + at.Y);
            return pieces;
        }).Where(p => p.Count > 0).ToList())).ToList();

    /// <summary>With slightly thin and slightly thick lines, for fills as the pane counts them (parity) and as SVG does (direction).</summary>
    private static char[] ColorsAt(List<(GlyphFill Fill, List<List<GlyphOutline.Piece>> Loops)> layers, double x, double y)
    {
        var colors = new[] { ' ', ' ', ' ', ' ' };
        foreach (var (fill, loops) in layers)
        {
            int crossings = 0, winding = 0;
            var nearest = double.MaxValue;
            foreach (var loop in loops)
            {
                foreach (var p in loop)
                {
                    if (Math.Min(p.X1, p.X2) < x + 1 && Math.Max(p.X1, p.X2) > x - 1 && Math.Min(p.Y1, p.Y2) < y + 1 && Math.Max(p.Y1, p.Y2) > y - 1)
                        nearest = Math.Min(nearest, Distance(p, x, y));
                    Count(p);
                }

                var last = loop[loop.Count - 1];
                Count(new GlyphOutline.Piece(last.X2, last.Y2, loop[0].X1, loop[0].Y1));
            }

            for (var i = 0; i < 4; i++)
            {
                if (fill != GlyphFill.None && (i < 2 ? crossings % 2 != 0 : winding != 0)) colors[i] = fill == GlyphFill.Body ? 'b' : 's';
                if (nearest <= HalfLine + (i % 2 == 0 ? -0.03 : 0.03)) colors[i] = 's';
            }

            void Count(GlyphOutline.Piece p)
            {
                if (p.Y1 > y == p.Y2 > y || x >= p.X1 + (p.X2 - p.X1) * (y - p.Y1) / (p.Y2 - p.Y1)) return;
                crossings++;
                winding += p.Y2 > p.Y1 ? 1 : -1;
            }
        }

        return colors;
    }

    private static double Distance(GlyphOutline.Piece p, double x, double y)
    {
        var (nx, ny) = PictureImport.Nearest((x, y), (p.X1, p.Y1), (p.X2, p.Y2));
        return Math.Sqrt((nx - x) * (nx - x) + (ny - y) * (ny - y));
    }
}
