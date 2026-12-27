using Microsoft.Msagl.Drawing;
using Xunit;
using SbPlus.Core.Layout;

namespace SbPlus.Core.Tests.Layout;

public class DrawingPaletteTests
{
    private static readonly DrawingPalette Dark = DrawingPalette.Dark;

    [Fact]
    public void Light_ChangesNothing()
    {
        var yellow = new Color(255, 255, 0);
        Assert.Equal(Color.Black, DrawingPalette.Light.MapLine(Color.Black));
        Assert.Equal(yellow, DrawingPalette.Light.MapLine(yellow));
        Assert.Equal(yellow, DrawingPalette.Light.MapFill(yellow));
    }

    [Fact]
    public void Dark_SwapsBlackAndWhite()
    {
        Assert.Equal(Color.White, Dark.MapLine(Color.Black));
        Assert.Equal(Color.White, Dark.MapFill(Color.Black));
        Assert.Equal(Color.White, Dark.Text);
        Assert.Equal(Dark.Background, Dark.MapFill(Color.White));
    }

    [Fact]
    public void Dark_KeepsTransparent()
    {
        Assert.Equal(Color.Transparent, Dark.MapLine(Color.Transparent));
        Assert.Equal(Color.Transparent, Dark.MapFill(Color.Transparent));
    }

    [Fact]
    public void Dark_KeepsAColorThatAlreadyShows() =>
        Assert.Equal(MsaglGraphAdapter.CriticalPathColor, Dark.MapLine(MsaglGraphAdapter.CriticalPathColor));

    [Fact]
    public void Dark_KeepsTheHueOfAColorItLightens()
    {
        var mapped = Dark.MapLine(new Color(0, 0, 160));
        Assert.True(mapped.B > mapped.R && mapped.B > mapped.G);
    }

    /// <summary>Lines can have any color a user gives a Revit system, so try the whole cube.</summary>
    [Fact]
    public void Dark_EveryColorIsReadable()
    {
        for (var r = 0; r <= 255; r += 51)
        for (var g = 0; g <= 255; g += 51)
        for (var b = 0; b <= 255; b += 51)
        {
            var paper = new Color((byte)r, (byte)g, (byte)b);
            var neutral = r == g && g == b;
            // A gray keeps its rank instead: one that is faint on paper is faint on black.
            if (!neutral)
            {
                Assert.True(DrawingPalette.Contrast(Dark.MapLine(paper), Dark.Background) >= DrawingPalette.MinLineContrast, $"line {paper}");
                Assert.True(DrawingPalette.Contrast(Dark.Text, Dark.MapFill(paper)) >= DrawingPalette.MinTextContrast, $"fill {paper}");
            }

            Assert.True(DrawingPalette.Contrast(Dark.MapText(paper), Dark.Background) >= DrawingPalette.MinTextContrast, $"text {paper}");
            foreach (var palette in new[] { DrawingPalette.Light, Dark })
                Assert.True(DrawingPalette.Contrast(palette.Readable(paper), palette.Background) >= DrawingPalette.MinLineContrast, $"readable {paper}");
        }
    }

    [Fact]
    public void GraphColors_GoToDarkAndBackAgain()
    {
        var graph = new Graph();
        var node = graph.AddNode("a");
        node.Attr.Color = Color.Black;
        node.Attr.FillColor = new Color(255, 248, 220);
        graph.AddNode("b");
        var edge = graph.AddEdge("a", "b");
        edge.Attr.Color = Color.Black;

        var colors = new GraphColors(graph);
        colors.Apply(Dark);
        colors.Apply(Dark);
        Assert.Equal(Color.White, edge.Attr.Color);
        Assert.Equal(Color.White, node.Attr.Color);
        Assert.Equal(Color.White, node.Label.FontColor);
        Assert.Equal(Dark.Background, graph.Attr.BackgroundColor);

        colors.Apply(DrawingPalette.Light);
        Assert.Equal(Color.Black, edge.Attr.Color);
        Assert.Equal(Color.Black, node.Attr.Color);
        Assert.Equal(new Color(255, 248, 220), node.Attr.FillColor);
        Assert.Equal(Color.Black, node.Label.FontColor);
        Assert.Equal(Color.White, graph.Attr.BackgroundColor);
    }
}
