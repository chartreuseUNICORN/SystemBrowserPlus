using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>How a picture becomes a symbol.</summary>
/// <param name="RemoveBackground">Whether pixels like <paramref name="Background"/> become transparent.</param>
/// <param name="Background">Colour to remove, "#RRGGBB"; null uses the corners of the picture.</param>
/// <param name="Tolerance">0 to 1: how far a colour may be from the background and still go.</param>
/// <param name="Recolor">True makes a stencil that is drawn in the component's line colour; false keeps the picture's colours.</param>
public sealed record PictureOptions(bool RemoveBackground, string? Background, double Tolerance, bool Recolor);

/// <summary>Prepares a picture for use in a symbol. Works on pixels only; reading and writing files is the caller's.</summary>
public static class PictureImport
{
    /// <summary>A longest side below this looks blurred when zoomed in.</summary>
    public const int SmallSide = 256;

    /// <summary>Pixels with less than this count as invisible.</summary>
    private const int VisibleAlpha = 64;

    /// <summary>Cells along the longest side of the grid the outline is traced on.</summary>
    private const int OutlineCells = 512;

    private const int MaxOutlinePoints = 240;

    private readonly record struct Rgb(int R, int G, int B)
    {
        public static Rgb White => new(255, 255, 255);

        /// <summary>The largest difference of the three colours, 0 to 255. It follows how much of an edge pixel is covered.</summary>
        public int Distance(byte[] bgra, int at) => Math.Max(
            Math.Abs(bgra[at] - B), Math.Max(Math.Abs(bgra[at + 1] - G), Math.Abs(bgra[at + 2] - R)));
    }

    /// <summary>
    /// What to start with: transparent pictures are used as they are, others lose their corner colour,
    /// with more tolerance for a JPEG. Black line art starts as a stencil.
    /// </summary>
    public static PictureOptions Suggest(PixelImage picture, bool isJpeg)
    {
        ArgumentNullException.ThrowIfNull(picture);

        var pixels = picture.Bgra;
        var tolerance = isJpeg ? 0.2 : 0.1;
        long clear = 0;
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] < 128) clear++;
        var transparent = clear * 4 * 200 > pixels.Length; // More than half a percent.

        var background = CornerColor(picture);
        long drawn = 0, dark = 0, colorful = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128 || !transparent && background.Distance(pixels, i) <= tolerance * 255) continue;
            drawn++;
            int high = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
            int low = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            if (high - low > 50) colorful++;
            else if (high < 96) dark++;
        }

        var lineArt = drawn > 0 && dark * 2 >= drawn && colorful * 50 <= drawn;
        return new PictureOptions(!transparent, null, tolerance, lineArt);
    }

    /// <summary>The picture with the options applied, as saved beside the symbol. The input is left alone.</summary>
    /// <remarks>
    /// Without <see cref="PictureOptions.Recolor"/> only background that reaches the border goes, so white
    /// parts of the drawing stay. A stencil shows lines, so there the background goes everywhere.
    /// </remarks>
    /// <exception cref="FormatException">The background is not a colour.</exception>
    public static PixelImage Apply(PixelImage picture, PictureOptions options)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(options);

        var result = picture with { Bgra = (byte[])picture.Bgra.Clone() };
        var background = options.Background is null ? CornerColor(picture) : Parse(options.Background);
        var tolerance = (int)(Math.Clamp(options.Tolerance, 0, 1) * 255);
        if (options.Recolor) MakeStencil(result.Bgra, options.RemoveBackground ? background : null, tolerance);
        else if (options.RemoveBackground) RemoveOuterBackground(result, background, tolerance);
        return result;
    }

    /// <summary>
    /// Outer edge of what is visible, as path data in symbol coordinates for <see cref="SymbolGlyph.Outline"/>,
    /// for a picture drawn centred at the given size with its proportions kept. Null when nothing is visible.
    /// </summary>
    public static string? Outline(PixelImage picture, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(picture);

        // A picture of many loose bits gets a coarser grid, on which they run together.
        for (var cells = OutlineCells; ; cells /= 2)
        {
            var parts = Trace(picture, cells, width, height);
            if (parts.Count == 0) return null;
            if (cells > 8 && parts.Sum(p => p.Count) > MaxOutlinePoints) continue;

            var path = new StringBuilder();
            foreach (var part in parts)
            {
                for (var i = 0; i < part.Count; i++)
                    path.Append(i == 0 ? "M " : "L ").Append(PathScale.Text(Math.Round(part[i].X, 2))).Append(' ')
                        .Append(PathScale.Text(Math.Round(part[i].Y, 2))).Append(' ');
                path.Append("Z ");
            }

            return path.ToString().TrimEnd();
        }
    }

    // ------------------------------------------------------------ background

    private static Rgb Parse(string color)
    {
        if (!Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) throw new FormatException($"color \"{color}\" must look like #1A2B3C");
        int Part(int at) => int.Parse(color.Substring(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb(Part(1), Part(3), Part(5));
    }

    /// <summary>The colour most corners have; white when they are transparent.</summary>
    private static Rgb CornerColor(PixelImage picture)
    {
        int w = picture.Width, h = picture.Height;
        var pixels = picture.Bgra;
        var corners = new[] { 0, w - 1, (h - 1) * w, h * w - 1 }.Select(p => 4 * p).Where(i => pixels[i + 3] >= 128).ToList();
        if (corners.Count == 0) return Rgb.White;
        return corners.Select(i => new Rgb(pixels[i + 2], pixels[i + 1], pixels[i]))
            .OrderByDescending(c => corners.Count(i => c.Distance(pixels, i) <= 25)).First();
    }

    /// <summary>Black, with the drawing in the alpha: edges that fade into the background stay smooth.</summary>
    private static void MakeStencil(byte[] pixels, Rgb? background, int tolerance)
    {
        var alphas = new int[256]; // Alpha, 0 to 255, by distance from the background.
        if (background is { } color)
        {
            var counts = new long[256];
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 3] >= VisibleAlpha) counts[color.Distance(pixels, i)]++;

            // The colour of the lines is fully opaque even when it is grey: a distance only few pixels exceed.
            var drawn = counts.Skip(tolerance + 1).Sum();
            var full = 255;
            for (long above = counts[255]; full > tolerance + 1 && above * 20 < drawn; above += counts[full]) full--;
            for (var d = tolerance + 1; d < 256; d++)
                alphas[d] = Math.Min(255, 255 * (d - tolerance) / (full - tolerance));
        }

        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (background is { } from) pixels[i + 3] = (byte)(pixels[i + 3] * alphas[from.Distance(pixels, i)] / 255);
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
        }
    }

    private static void RemoveOuterBackground(PixelImage picture, Rgb background, int tolerance)
    {
        int w = picture.Width, h = picture.Height;
        var pixels = picture.Bgra;
        var open = new bool[w * h];
        for (var p = 0; p < open.Length; p++)
            open[p] = pixels[4 * p + 3] < VisibleAlpha || background.Distance(pixels, 4 * p) <= tolerance;
        FloodFromBorder(open, w, h, (from, to) =>
        {
            for (var i = 4 * from; i < 4 * to; i += 4)
                if (background.Distance(pixels, i) <= tolerance) Array.Clear(pixels, i, 4); // Faint edges of the drawing stay.
        });
    }

    /// <summary>
    /// Visits every open cell that connects to the border sideways or up and down, a stretch of a row at
    /// a time (first cell, cell after the last), and closes it.
    /// </summary>
    private static void FloodFromBorder(bool[] open, int w, int h, Action<int, int> visit)
    {
        var seeds = new Stack<int>();
        for (var x = 0; x < w; x++)
        {
            Fill(x);
            Fill((h - 1) * w + x);
        }

        for (var y = 0; y < h; y++)
        {
            Fill(y * w);
            Fill(y * w + w - 1);
        }

        void Fill(int start)
        {
            if (!open[start]) return;
            seeds.Push(start);
            while (seeds.Count > 0)
            {
                var seed = seeds.Pop();
                if (!open[seed]) continue;
                int row = seed / w * w, from = seed, to = seed + 1;
                while (from > row && open[from - 1]) from--;
                while (to < row + w && open[to]) to++;
                for (var p = from; p < to; p++) open[p] = false;
                visit(from, to);
                if (row > 0) Seed(from - w, to - w);
                if (row + w < open.Length) Seed(from + w, to + w);
            }
        }

        void Seed(int from, int to)
        {
            for (var p = from; p < to; p++)
                if (open[p] && (p == from || !open[p - 1])) seeds.Push(p);
        }
    }

    // ------------------------------------------------------------ outline

    /// <summary>The outer edge of every visible part, in symbol coordinates.</summary>
    private static List<List<(double X, double Y)>> Trace(PixelImage picture, int cells, double width, double height)
    {
        int w = picture.Width, h = picture.Height, longest = Math.Max(w, h);
        int columns = w, rows = h;
        if (longest > cells)
        {
            columns = Math.Max(1, (int)Math.Round((double)w * cells / longest));
            rows = Math.Max(1, (int)Math.Round((double)h * cells / longest));
        }

        // A free cell on every side, so that the outside is one area and no neighbour is off the grid.
        var wide = columns + 2;
        var solid = Enumerable.Repeat(true, wide * (rows + 2)).ToArray();
        var outside = Enumerable.Repeat(true, solid.Length).ToArray();
        var column = Enumerable.Range(0, w).Select(x => (int)((long)x * columns / w) + 1).ToArray();
        for (var y = 0; y < h; y++)
        {
            var row = ((int)((long)y * rows / h) + 1) * wide;
            for (int x = 0, at = 4 * y * w + 3; x < w; x++, at += 4)
                if (picture.Bgra[at] >= VisibleAlpha) outside[row + column[x]] = false;
        }

        // What the outside does not reach is inside the drawing, visible or not.
        FloodFromBorder(outside, wide, rows + 2, (from, to) => Array.Clear(solid, from, to - from));

        var scale = Math.Min(width / w, height / h);
        double cellWidth = scale * w / columns, cellHeight = scale * h / rows;
        // Slanted edges are stairs of cells, which must become straight.
        var tolerance = Math.Max(0.3, 0.75 * Math.Max(cellWidth, cellHeight));

        var parts = new List<List<(double X, double Y)>>();
        var traced = new bool[solid.Length];
        for (var start = wide; start < solid.Length; start++)
        {
            if (!solid[start] || solid[start - wide] || traced[start]) continue;
            var corners = Follow(solid, traced, wide, start)
                .Select(c => ((c.X - 1 - columns / 2.0) * cellWidth, (c.Y - 1 - rows / 2.0) * cellHeight)).ToList();
            parts.Add(Simplify(corners, tolerance));
        }

        return parts;
    }

    /// <summary>The corners of the edge of one part, clockwise from the top left of a cell with nothing above it.</summary>
    private static List<(int X, int Y)> Follow(bool[] solid, bool[] traced, int wide, int start)
    {
        var corners = new List<(int X, int Y)>();
        int x = start % wide, y = start / wide, startX = x, startY = y;
        int dx = 1, dy = 0;
        do
        {
            corners.Add((x, y));
            // Along one straight stretch, with the part on the right hand.
            while (true)
            {
                if (dx == 1) traced[y * wide + x] = true;
                x += dx;
                y += dy;
                // The two cells ahead of this corner.
                bool left = IsSolid(dx + dy, dy - dx), right = IsSolid(dx - dy, dy + dx);
                if (left) (dx, dy) = (dy, -dx); // Parts that touch at a corner are one.
                else if (!right) (dx, dy) = (-dy, dx);
                else continue;
                break;
            }
        }
        while (x != startX || y != startY || dx != 1);

        return corners;

        // The cell at a corner, in the quarter these signs point to.
        bool IsSolid(int sx, int sy) => solid[(sy > 0 ? y : y - 1) * wide + (sx > 0 ? x : x - 1)];
    }

    /// <summary>Leaves out corners of a closed line that are closer to it than the tolerance (Douglas-Peucker).</summary>
    private static List<(double X, double Y)> Simplify(List<(double X, double Y)> points, double tolerance)
    {
        var keep = new bool[points.Count + 1];
        points.Add(points[0]);
        var far = 0;
        for (var i = 1; i < points.Count; i++)
            if (Length(points[0], points[i]) > Length(points[0], points[far])) far = i;
        keep[0] = keep[far] = true;

        var open = new Stack<(int From, int To)>();
        open.Push((0, far));
        open.Push((far, points.Count - 1));
        while (open.Count > 0)
        {
            var (from, to) = open.Pop();
            var worst = tolerance;
            var at = -1;
            for (var i = from + 1; i < to; i++)
                if (Distance(points[i], points[from], points[to]) is var d && d > worst) (worst, at) = (d, i);
            if (at < 0) continue;
            keep[at] = true;
            open.Push((from, at));
            open.Push((at, to));
        }

        return points.Where((_, i) => keep[i]).ToList();
    }

    private static double Length((double X, double Y) a, (double X, double Y) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Distance of a point from the stretch between two others.</summary>
    private static double Distance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var (x, y) = Nearest(p, a, b);
        return Length(p, (x, y));
    }

    /// <summary>The place on the stretch from a to b nearest to a point.</summary>
    internal static (double X, double Y) Nearest((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, square = dx * dx + dy * dy;
        var t = square == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / square, 0, 1);
        return (a.X + t * dx, a.Y + t * dy);
    }
}
