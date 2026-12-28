using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public sealed class SymbolFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sbplus-symbols").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Valve = """
        {
          "width": 40, "height": 24,
          "paths": [ { "data": "M-20,-12L20 12 L 20 -12 L -20 12 Z", "fill": "Body" } ],
          "ports": [ { "name": "in", "side": "Left", "flow": "In" }, { "name": "out", "side": "Right", "at": 4 } ],
          "texts": [ { "text": "{Mark}", "y": -8 } ],
        }
        """;

    private void Save(string name, string text) => File.WriteAllText(Path.Combine(_folder, name), text);

    private static SysNode Node(params (string Key, object? Value)[] metadata) => new()
    {
        Id = "n", Kind = NodeKind.InlineComponent, ElementId = 1, Name = "n", Category = "Pipe Accessories",
        Metadata = metadata.ToDictionary(m => m.Key, m => m.Value),
    };

    private static (Microsoft.Msagl.Drawing.Graph Graph, SymbolPlacement Placement) Attach(SysNode node, SymbolCatalog catalog, string symbol)
    {
        var settings = new DisciplineSettings
        {
            ComponentRules = [new ComponentRule { Match = "Pipe Accessories", Symbol = symbol }],
        };
        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "n", Nodes = [node], Edges = [],
        };
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings, catalog);
        return (graph, SymbolPlacement.Of(graph.FindNode("n"))!);
    }

    [Fact]
    public void Parse_PlacesPortsOnTheEdge_AndNormalizesPaths()
    {
        var glyph = SymbolFile.Parse(Valve, _folder);
        Assert.Equal("M -20 -12 L 20 12 L 20 -12 L -20 12 Z", Assert.Single(glyph.Paths).Data);
        Assert.Equal(
            [new GlyphPort(-20, 0, Side.Left, PortFlow.In, "in"), new GlyphPort(20, 4, Side.Right, PortFlow.Any, "out")],
            glyph.Ports);
        Assert.Equal(new GlyphText("{Mark}", 0, -8), Assert.Single(glyph.Texts));
    }

    [Fact]
    public void EveryBuiltInSymbol_SurvivesBeingWrittenAndRead()
    {
        foreach (var kind in Enum.GetValues<SymbolKind>())
        {
            if (SymbolLibrary.Get(kind) is not { } glyph) continue;
            var read = SymbolFile.Parse(SymbolFile.Write(glyph), _folder);
            Assert.Equal((glyph.Width, glyph.Height, glyph.CanRotate, glyph.IsLine, glyph.HideDefaultLabel),
                (read.Width, read.Height, read.CanRotate, read.IsLine, read.HideDefaultLabel));
            Assert.Equal(glyph.Ports, read.Ports);
            Assert.Equal(glyph.Texts, read.Texts);
            Assert.Equal(glyph.Paths.Count, read.Paths.Count);
        }
    }

    [Theory]
    [InlineData("""{ "width": 0, "height": 5, "paths": [ { "data": "M 0 0" } ] }""", "width and height")]
    [InlineData("""{ "width": 5, "height": 5 }""", "at least one path, image or text")]
    [InlineData("""{ "width": 5, "height": 5, "paths": [ { "data": "M 0 0 C 1 2 3 4 5 6" } ] }""", "commands M, L, A and Z")]
    [InlineData("""{ "width": 5, "height": 5, "paths": [ { "data": "M 0 0 L 1" } ] }""", "L needs 2 numbers")]
    [InlineData("""{ "width": 5, "height": 5, "paths": [ { "data": "M 0 0 1 1" } ] }""", "repeat the command")]
    [InlineData("""{ "width": 5, "height": 5, "paths": [ { "data": "M 0 0" } ], "ports": [ { "side": "Left", "at": 9 } ] }""", "off the symbol")]
    [InlineData("""{ "width": 5, "height": 5, "paths": [ { "data": "M 0 0" } ], "ports": [ { "name": "a" } ] }""", "needs a side")]
    [InlineData("""{ "width": 5, "height": 5, "images": [ { "file": "../secret.png" } ] }""", "without a folder")]
    [InlineData("""{ "width": 5, "height": 5, "images": [ { "file": "missing.png" } ] }""", "not in the symbol folder")]
    [InlineData("""{ "width": 5, "height": 5, "colour": 1 }""", "colour")]
    [InlineData("null", "empty")]
    [InlineData("{", "")]
    public void ABadFile_IsReportedByName_AndTheOthersStillLoad(string json, string reason)
    {
        Save("Bad.json", json);
        Save("Good.json", Valve);
        var catalog = SymbolCatalog.Load(_folder);
        Assert.Equal(["Good"], catalog.CustomNames);
        var problem = Assert.Single(catalog.Problems);
        Assert.StartsWith("Bad.json: ", problem);
        Assert.Contains(reason, problem);
    }

    [Fact]
    public void AFileNamedAfterABuiltIn_ReplacesIt()
    {
        Save("pump.json", Valve);
        var catalog = SymbolCatalog.Load(_folder);
        Assert.Equal(40, catalog.Get(nameof(SymbolKind.Pump))!.Width);
        Assert.Single(catalog.Names, n => n.Equals("Pump", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AMissingFolder_GivesTheBuiltInSymbols()
    {
        var catalog = SymbolCatalog.Load(Path.Combine(_folder, "none"));
        Assert.Empty(catalog.Problems);
        Assert.True(catalog.Contains("Pump"));
    }

    [Fact]
    public void ARuleNamingAMissingSymbol_IsPassedOver()
    {
        var settings = new DisciplineSettings
        {
            ComponentRules =
            [
                new ComponentRule { Match = "Pipe Accessories", Symbol = "Gone" },
                new ComponentRule { Match = "Pipe Accessories", Symbol = "GlobeValve" },
            ],
        };
        Assert.Equal("GlobeValve", SymbolResolver.Resolve(Node(), settings).Symbol);
    }

    [Fact]
    public void Texts_FollowTheParameter()
    {
        Save("Mine.json", Valve);
        var (_, placement) = Attach(Node(("Mark", "V-1")), SymbolCatalog.Load(_folder), "Mine");
        Assert.Equal(["V-1"], placement.Texts);
        Assert.False(placement.UpdateTexts(Node(("Mark", "V-1")), markMissing: true));
        Assert.True(placement.UpdateTexts(Node(("Mark", "V-2")), markMissing: true));
        Assert.Equal(["V-2"], placement.Texts);
        placement.UpdateTexts(Node(("Mark", null)), markMissing: true);
        Assert.Equal([""], placement.Texts);
    }

    [Fact]
    public void TypeImage_IsEmbeddedInTheSvg_AndAFrameStandsInWithoutOne()
    {
        Save("Photo.json", """{ "width": 30, "height": 20, "images": [ { "typeImage": true } ], "ports": [ { "side": "Left" } ] }""");
        var catalog = SymbolCatalog.Load(_folder);
        var picture = Path.Combine(_folder, "type.png");
        File.WriteAllBytes(picture, [1, 2, 3]);

        var (graph, placement) = Attach(Node((SymbolResolver.TypeImageKey, picture)), catalog, "Photo");
        Assert.Empty(placement.Glyph!.Paths);
        SchematicLayoutEngine.Layout(graph, (_, _) => (10, 10));
        Assert.Contains("data:image/png;base64,AQID", SymbolSvg.Render(graph));

        (graph, placement) = Attach(Node(), catalog, "Photo");
        Assert.Single(placement.Glyph!.Paths);
        SchematicLayoutEngine.Layout(graph, (_, _) => (10, 10));
        Assert.DoesNotContain("<image", SymbolSvg.Render(graph));
    }

    [Fact]
    public void ARecoloredPicture_TakesTheLineColor_InTheSvgAndInTheFile()
    {
        File.WriteAllBytes(Path.Combine(_folder, "a.png"), [1, 2, 3]);
        Save("Art.json", """{ "width": 30, "height": 20, "images": [ { "file": "a.png", "recolor": true }, { "file": "a.png", "x": 5, "recolor": true } ] }""");
        var catalog = SymbolCatalog.Load(_folder);
        var glyph = catalog.Get("Art")!;
        Assert.Equal(glyph.Images, SymbolFile.Parse(SymbolFile.Write(glyph), _folder).Images);
        Assert.All(glyph.QuarterTurned().Images, i => Assert.True(i.Recolor));
        Assert.DoesNotContain("recolor", SymbolFile.Write(glyph with { Images = [glyph.Images[0] with { Recolor = false }] }));

        var (graph, placement) = Attach(Node(), catalog, "Art");
        SchematicLayoutEngine.Layout(graph, (_, _) => (10, 10));
        var svg = SymbolSvg.Render(graph);
        var id = $"recolor-{placement.Stroke.R:X2}{placement.Stroke.G:X2}{placement.Stroke.B:X2}";
        Assert.Equal(2, svg.Split($"<filter id=\"{id}\"").Length);
        Assert.Equal(3, svg.Split($"filter=\"url(#{id})\"").Length);
    }

    [Theory]
    [InlineData("\"typeImage\": true")]
    [InlineData("\"file\": \"a.jpg\"")]
    public void RecoloringAnOpaquePicture_IsRefused(string image) => Assert.Contains("recolor", Assert.Throws<FormatException>(() =>
        SymbolFile.Parse($$"""{ "width": 30, "height": 20, "images": [ { {{image}}, "recolor": true } ] }""", _folder)).Message);

    [Fact]
    public void Write_KeepsAnchorsAndMovedPaths()
    {
        var glyph = new SymbolGlyph
        {
            Width = 20, Height = 20, Paths = [new GlyphPath("M -5 0 A 5 5 0 1 1 5 0 Z", X: 2, Y: -3)],
            Anchors = new Dictionary<string, (double, double)> { ["bus"] = (1, -10) },
        };
        var read = SymbolFile.Parse(SymbolFile.Write(glyph), _folder);
        Assert.Equal("M -3 -3 A 5 5 0 1 1 7 -3 Z", read.Paths[0].Data);
        Assert.Equal(glyph.Anchors, read.Anchors);
    }

    [Fact]
    public void Combine_CarriesPortsToTheEdge_AndKeepsRepeatedPiecesApart()
    {
        var way = new SymbolGlyph
        {
            Width = 20, Height = 30, Paths = [new GlyphPath("M 0 -15 L 0 15")],
            Ports = [new GlyphPort(0, 15, Side.Bottom, Name: "load")],
            Texts = [new GlyphText("{Rating}", 5)],
            Anchors = new Dictionary<string, (double, double)> { ["bus"] = (0, -15) },
        };
        var ways = Enumerable.Range(0, 42).Select(i => new GlyphPiece(way, i * 20, 0, $"{i}.")).ToList();
        var board = GlyphAssembly.Combine(ways, margin: 6, outline: true);

        Assert.Equal((42 * 20 + 12, 42), (board.Width, board.Height));
        Assert.False(board.CanRotate);
        Assert.Equal(42, board.Ports.Select(p => p.Name).Distinct().Count());
        Assert.Equal("41.load", board.Ports[41].Name);
        Assert.All(board.Ports, p => Assert.Equal(board.Height / 2, p.Y));
        Assert.Equal(20, board.Ports[1].X - board.Ports[0].X);
        Assert.Equal((-410d, -15d), board.Anchors["0.bus"]);
        Assert.Equal(1 + 42 * 2, board.Paths.Count);
    }

    [Fact]
    public void ManyLines_OnASymbolWithManyPorts_EachGetTheirOwn()
    {
        // More ports than bits in an int, and more combinations than can be searched.
        var ports = Enumerable.Range(0, 42).Select(i => new GlyphPort(i * 20 - 410, 21, Side.Bottom)).ToList();
        var glyph = new SymbolGlyph { Width = 840, Height = 42, Paths = [], Ports = ports, CanRotate = false };
        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Electrical, RootNodeId = "b",
            Nodes =
            [
                new SysNode { Id = "b", Kind = NodeKind.Panel, ElementId = 1, Name = "n" },
                .. Enumerable.Range(0, 30).Select(i => new SysNode { Id = $"c{i}", Kind = NodeKind.Panel, ElementId = 2 + i, Name = "n" }),
            ],
            Edges = Enumerable.Range(0, 30).Select(i => new SysEdge { SourceId = "b", TargetId = $"c{i}", Kind = EdgeKind.Logical }).ToList(),
        };
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom };
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings);
        graph.FindNode("b").UserData = new SymbolPlacement { Symbol = "Board", Glyph = glyph, Snap = SnapMode.ConnectionPoints, RunIn = 10 };
        SchematicLayoutEngine.Layout(graph, (_, _) => (10, 10));

        var starts = graph.Edges.Select(e => Math.Round(e.GeometryEdge.Curve.Start.X, 1)).ToList();
        Assert.Equal(30, starts.Distinct().Count());
    }
}
