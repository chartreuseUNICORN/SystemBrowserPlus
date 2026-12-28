using System.Diagnostics;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

public class PictureImportTests
{
    /// <summary>Colour of a pixel as 0xAARRGGBB.</summary>
    internal static PixelImage Picture(int width, int height, Func<int, int, uint> color)
    {
        var bytes = new byte[4 * width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var c = color(x, y);
            var at = 4 * (y * width + x);
            (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]) = ((byte)c, (byte)(c >> 8), (byte)(c >> 16), (byte)(c >> 24));
        }

        return new PixelImage(width, height, bytes);
    }

    private const uint White = 0xFFFFFFFF, Black = 0xFF000000, Clear = 0;

    private static uint At(PixelImage p, int x, int y)
    {
        var at = 4 * (y * p.Width + x);
        return (uint)(p.Bgra[at] | p.Bgra[at + 1] << 8 | p.Bgra[at + 2] << 16) | (uint)p.Bgra[at + 3] << 24;
    }

    private static double Radius(int x, int y, int size) => Math.Sqrt(Math.Pow(x + 0.5 - size / 2.0, 2) + Math.Pow(y + 0.5 - size / 2.0, 2));

    /// <summary>A ring of 40 to 45 pixels on white, with smooth edges.</summary>
    private static PixelImage Ring(uint ink = 0) => Picture(100, 100, (x, y) =>
    {
        var r = Radius(x, y, 100);
        var cover = Math.Max(0, Math.Min(1, Math.Min(45.5 - r, r - 39.5)));
        uint Mix(int shift) => (uint)Math.Round(255 + (((ink >> shift) & 255) - 255.0) * cover) << shift;
        return Black | Mix(16) | Mix(8) | Mix(0);
    });

    [Fact]
    public void Suggest_TellsLineArtFromPicturesAndTransparentOnes()
    {
        Assert.Equal(new PictureOptions(true, null, 0.1, true), PictureImport.Suggest(Ring(), false));
        Assert.False(PictureImport.Suggest(Ring(0xC03020), false).Recolor);
        Assert.True(PictureImport.Suggest(Ring(), true).Tolerance > 0.1);

        var clear = PictureImport.Suggest(Picture(20, 20, (x, _) => x < 10 ? 0xFF3060C0 : Clear), false);
        Assert.Equal((false, false), (clear.RemoveBackground, clear.Recolor));
        Assert.True(PictureImport.Suggest(Picture(20, 20, (x, _) => x < 10 ? Black : Clear), false).Recolor);
    }

    [Fact]
    public void Colors_LoseOnlyTheBackgroundAroundTheDrawing()
    {
        var ring = Ring();
        var before = (byte[])ring.Bgra.Clone();
        var result = PictureImport.Apply(ring, new PictureOptions(true, null, 0.1, false));
        Assert.Equal(before, ring.Bgra);
        Assert.Equal(Clear, At(result, 0, 0));
        Assert.Equal(Clear, At(result, 99, 50));
        Assert.Equal(White, At(result, 50, 50));
        Assert.Equal(Black, At(result, 7, 50));
        Assert.Equal(before, PictureImport.Apply(ring, new PictureOptions(false, null, 0.1, false)).Bgra);
    }

    [Theory]
    [InlineData(0x000000u)]
    [InlineData(0x808080u)]
    [InlineData(0xC03020u)]
    public void AStencil_IsBlackWithSmoothEdges_AndSeesThroughEnclosedWhite(uint ink)
    {
        var result = PictureImport.Apply(Ring(ink), new PictureOptions(true, null, 0.1, true));
        Assert.Equal(Clear, At(result, 0, 0));
        Assert.Equal(Clear, At(result, 50, 50));
        Assert.Equal(Black, At(result, 7, 50));
        Assert.All(Enumerable.Range(0, 10000), i => Assert.Equal(0u, At(result, i % 100, i / 100) & 0xFFFFFF));
        Assert.Contains(Enumerable.Range(0, 10000), i => At(result, i % 100, i / 100) >> 24 is > 60 and < 200);
    }

    [Fact]
    public void AStencilOfATransparentPicture_KeepsItsAlpha()
    {
        var picture = Picture(3, 1, (x, _) => x == 0 ? Clear : x == 1 ? 0x80FF0000 : White);
        var kept = PictureImport.Apply(picture, new PictureOptions(false, null, 0.1, true));
        Assert.Equal([0u, 0x80000000, Black], new[] { 0, 1, 2 }.Select(x => At(kept, x, 0)));
        // With transparent corners the background is white.
        var clear = PictureImport.Apply(Picture(3, 3, (x, y) => x == 1 ? (y == 1 ? White : Black) : Clear), new PictureOptions(true, null, 0.1, true));
        Assert.Equal((Clear, Black), (At(clear, 1, 1), At(clear, 1, 0)));
    }

    [Fact]
    public void ABackgroundColor_IsUsedInPlaceOfTheCorners()
    {
        var picture = Picture(9, 9, (x, _) => x < 3 ? 0xFF00FF00 : White);
        var result = PictureImport.Apply(picture, new PictureOptions(true, "#00ff00", 0.05, false));
        Assert.Equal((Clear, White), (At(result, 0, 0), At(result, 5, 5)));
        Assert.Throws<FormatException>(() => PictureImport.Apply(picture, new PictureOptions(true, "green", 0.05, false)));
    }

    private static double Reach(string outline, double width, double height, Side side, double along)
    {
        var glyph = new SymbolGlyph { Width = width, Height = height, Paths = [], Outline = outline };
        var (ox, oy) = PortAssigner.Outward(side);
        var at = side is Side.Left or Side.Right
            ? new Attachment(ox * width / 2, along, side) : new Attachment(along, oy * height / 2, side);
        return GlyphOutline.Reach(glyph, 0, at).Inset;
    }

    private static int Points(string outline) => outline.Count(c => c is 'M' or 'L');

    [Fact]
    public void Outline_OfAFullPicture_IsItsFrame_FittedIntoTheBox()
    {
        Assert.Equal("M -45 -22.5 L 45 -22.5 L 45 22.5 L -45 22.5 Z", PictureImport.Outline(Picture(200, 100, (_, _) => White), 90, 45));
        Assert.Equal("M -45 -22.5 L 45 -22.5 L 45 22.5 L -45 22.5 Z", PictureImport.Outline(Picture(200, 100, (_, _) => White), 90, 90));
        Assert.Null(PictureImport.Outline(Picture(20, 10, (_, _) => Clear), 90, 45));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(300)]
    [InlineData(1500)]
    public void Outline_OfADisc_IsWhereItsEdgeIs(int size)
    {
        var disc = Picture(size, size, (x, y) => Radius(x, y, size) < size * 0.4 ? Black : Clear);
        var outline = PictureImport.Outline(disc, 90, 90)!;
        Assert.InRange(Points(outline), 12, 100);
        foreach (var along in new[] { -30.0, -12, 0, 7, 25 })
        foreach (var side in new[] { Side.Left, Side.Right, Side.Top, Side.Bottom })
            Assert.InRange(Reach(outline, 90, 90, side, along) - (45 - Math.Sqrt(36 * 36 - along * along)), -1.2, 1.2);
        Assert.InRange(Reach(outline, 90, 90, Side.Left, 0), 8.5, 9.5);
    }

    [Fact]
    public void Outline_HasEveryPart_AndLeavesOutHoles()
    {
        var two = Picture(300, 100, (x, y) => y is >= 20 and < 80 && (x is >= 10 and < 90 && !(x is >= 30 and < 60 && y is >= 40 and < 60) || x is >= 200 and < 290) ? Black : Clear);
        var outline = PictureImport.Outline(two, 90, 30)!;
        Assert.Equal((2, 8), (outline.Count(c => c == 'M'), Points(outline)));
        Assert.Equal(3, Reach(outline, 90, 30, Side.Left, 0), 1);
        Assert.Equal(3, Reach(outline, 90, 30, Side.Right, 0), 1);
        Assert.Equal(6, Reach(outline, 90, 30, Side.Top, 25), 1);
    }

    [Fact]
    public void Outline_StaysShort_ForAPictureOfManyBits()
    {
        var random = new Random(3);
        var dust = Picture(1000, 1000, (_, _) => random.Next(200) == 0 ? Black : Clear);
        Assert.InRange(Points(PictureImport.Outline(dust, 90, 90)!), 4, 240);
        var lines = PictureImport.Outline(Picture(1000, 1000, (x, y) => (x + y) % 100 == 0 ? Black : Clear), 90, 90)!;
        Assert.InRange(Points(lines), 4, 240);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(700, 1)]
    [InlineData(2, 2000)]
    public void SmallAndThinPictures_Work(int width, int height)
    {
        var picture = Picture(width, height, (_, _) => Black);
        Assert.NotNull(PictureImport.Outline(picture, 90, 90));
        foreach (var recolor in new[] { false, true })
            Assert.Null(PictureImport.Outline(PictureImport.Apply(picture, new PictureOptions(true, null, 0.1, recolor)), 90, 90));
    }

    [Fact]
    public void ALargePicture_IsQuick()
    {
        var picture = Picture(4000, 4000, (x, y) => Radius(x, y, 4000) is > 1500 and < 1700 || (x / 40 + y / 40) % 9 == 0 ? Black : White);
        foreach (var recolor in new[] { false, true })
        {
            var clock = Stopwatch.StartNew();
            var result = PictureImport.Apply(picture, new PictureOptions(true, null, 0.1, recolor));
            Assert.NotNull(PictureImport.Outline(result, 90, 90));
            Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms"); // About 0.3 s in a release build.
        }
    }
}
