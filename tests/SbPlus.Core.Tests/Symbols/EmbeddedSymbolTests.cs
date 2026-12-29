using System.Text.Json;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public class EmbeddedSymbolTests
{
    private const string Chiller = """
        {
          // drawn by hand
          "width": 60, "height": 40,
          "paths": [ { "data": "M -30 -20 L 30 -20 L 30 20 L -30 20 Z", "fill": "Body" } ],
          "ports": [ { "name": "chws", "side": "Right", "at": -10 }, { "name": "chwr", "side": "Right", "at": 10 } ],
          "texts": [ { "text": "{Mark} °", "y": 0 } ],
          "anchors": { "top": [0, -20] },
        }
        """;

    private static readonly ConnectorLink Supply = new(2, "chws", "Leaving water", "SupplyHydronic", new Vector3(1, 0, 0.1), new Vector3(1, 0, 0));
    private static readonly ConnectorLink Return = new(3, "chwr", System: "ReturnHydronic");

    private static string Text(string symbol = Chiller, params ConnectorLink[] links) => EmbeddedSymbol.Write("AcmeChiller", symbol, links);

    private static string Raw(string symbol, string connectors = "[]", string version = "1", string name = "\"A\"") =>
        $$"""{ "version": {{version}}, "name": {{name}}, "symbol": {{symbol}}, "connectors": {{connectors}} }""";

    private const string Small = """{ "width": 10, "height": 10, "paths": [ { "data": "M 0 0 L 1 1" } ], "ports": [ { "name": "a", "side": "Left" } ] }""";

    [Fact]
    public void WrittenSymbol_ReadsBackWhole()
    {
        var check = EmbeddedSymbolChecker.Check(Text(Chiller, Supply, Return));

        Assert.Equal(EmbeddedSymbolState.Usable, check.State);
        Assert.Empty(check.Problems);
        Assert.Equal("AcmeChiller", check.Symbol!.Name);
        Assert.Equal([Supply, Return], check.Symbol.Connectors);
        Assert.Equal(["chws", "chwr"], check.Symbol.Glyph.Ports.Select(p => p.Name));
        Assert.Equal("{Mark} °", check.Symbol.Glyph.Texts.Single().Format);
        Assert.Equal((0, -20), check.Symbol.Glyph.Anchors["top"]);
    }

    [Fact]
    public void LinkFor_LeadsAConnectorToItsPort()
    {
        var symbol = EmbeddedSymbolChecker.Check(Text(Chiller, Supply, Return)).Symbol!;

        var link = symbol.LinkFor("Water Cooled Chiller", "500 ton");

        Assert.Equal(("Water Cooled Chiller", "AcmeChiller", "500 ton"), (link.Family, link.Symbol, link.Type));
        Assert.Equal("chwr", link.PortFor(new EdgeEndpoint { ConnectorId = 3 }, null, symbol.Glyph));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n")]
    public void NoText_IsNoProblem(string? text)
    {
        var check = EmbeddedSymbolChecker.Check(text);

        Assert.Equal(EmbeddedSymbolState.None, check.State);
        Assert.Empty(check.Problems);
    }

    [Fact]
    public void NewerVersion_IsToldApart_EvenWithUnknownFields()
    {
        var check = EmbeddedSymbolChecker.Check("""{ "version": 2, "layers": [], "symbol": 5 }""");

        Assert.Equal(EmbeddedSymbolState.TooNew, check.State);
        Assert.Contains("update the add-in", check.Problems.Single());
    }

    public static TheoryData<string, string> BrokenTexts => new()
    {
        { "not JSON", "hello" },
        { "a list", "[1]" },
        { "null", "null" },
        { "cut off", Raw(Small)[..40] },
        { "no version", """{ "name": "A", "symbol": {} }""" },
        { "a version in words", Raw(Small, version: "\"1\"") },
        { "version 0", Raw(Small, version: "0") },
        { "no name", Raw(Small, name: "null") },
        { "no symbol", """{ "version": 1, "name": "A" }""" },
        { "a symbol that is a number", Raw("5") },
        { "an empty symbol", Raw("{}") },
        { "an unknown field", """{ "version": 1, "name": "A", "extra": 1, "symbol": {} }""" },
        { "a bad path", Raw("""{ "width": 10, "height": 10, "paths": [ { "data": "M 0 0 C 1 1" } ] }""") },
        { "connectors that are no list", Raw(Small, "5") },
        { "a point at infinity", Raw("""{ "width": 10, "height": 10, "paths": [ { "data": "M 0 0 L 1e999 1" } ] }""") },
        { "a text far away", Raw("""{ "width": 10, "height": 10, "paths": [ { "data": "M 0 0 L 1 1" } ], "texts": [ { "text": "x", "x": 1e200 } ] }""") },
    };

    [Theory]
    [MemberData(nameof(BrokenTexts))]
    public void BrokenText_IsReportedAndNotDrawn(string what, string text)
    {
        var check = EmbeddedSymbolChecker.Check(text);

        Assert.True(check.State == EmbeddedSymbolState.Broken, what);
        Assert.Null(check.Symbol);
        Assert.NotEmpty(Assert.Single(check.Problems));
    }

    [Theory]
    [InlineData("""{ "file": "valve.png" }""")]
    [InlineData("""{ "typeImage": true }""")]
    [InlineData("""{ "file": "..\\..\\secret.png" }""")]
    public void Picture_CannotBeCarried_AndTheMessageSaysSo(string image)
    {
        var check = EmbeddedSymbolChecker.Check(Text($$"""{ "width": 10, "height": 10, "Images": [ {{image}} ] }"""));

        Assert.Equal(EmbeddedSymbolState.Broken, check.State);
        Assert.Contains("has a picture", check.Problems.Single());
    }

    [Fact]
    public void TooLongText_IsNotRead()
    {
        var check = EmbeddedSymbolChecker.Check(Text() + new string(' ', EmbeddedSymbol.MaxLength));

        Assert.Equal(EmbeddedSymbolState.Broken, check.State);
        Assert.Contains("too large", check.Problems.Single());
    }

    [Fact]
    public void BadLinks_AreLeftOut_AndTheRestStays()
    {
        var check = EmbeddedSymbolChecker.Check(Raw(Small, """
            [ { "id": 1, "port": "A" }, { "id": 1, "port": "a" }, { "id": 2, "port": "gone" }, { "port": "a" }, { "id": 4 }, null, 7,
              { "id": -1, "port": "a" }, { "id": -1, "port": "a" } ]
            """));

        Assert.Equal(EmbeddedSymbolState.Usable, check.State);
        Assert.Equal([1, -1, -1], check.Symbol!.Connectors.Select(c => c.Id));
        Assert.Equal(6, check.Problems.Count);
        Assert.Contains(check.Problems, p => p.Contains("linked twice"));
        Assert.Contains(check.Problems, p => p.Contains("\"gone\""));
    }

    [Fact]
    public void LinkWithoutItsConnector_IsReported_ButKept()
    {
        var check = EmbeddedSymbolChecker.Check(Text(Chiller, Supply, Return), [(new EdgeEndpoint { ConnectorId = 2 }, "SupplyHydronic")]);

        Assert.Equal(EmbeddedSymbolState.Usable, check.State);
        Assert.Equal(2, check.Symbol!.Connectors.Count);
        Assert.Contains("\"chwr\"", check.Problems.Single());
    }

    [Fact]
    public void ConnectorWithANewId_IsFoundAgainByItsSystem()
    {
        var check = EmbeddedSymbolChecker.Check(Text(Chiller, Return), [(new EdgeEndpoint { ConnectorId = 9 }, "ReturnHydronic")]);

        Assert.Empty(check.Problems);
    }

    [Fact]
    public void Same_LooksAtTheMeaning()
    {
        Assert.True(EmbeddedSymbol.Same("""{ "a": 1, "b": [1, 2] }""", """{"b":[1,2],"a":1}"""));
        Assert.False(EmbeddedSymbol.Same("""{ "a": [1, 2] }""", """{ "a": [2, 1] }"""));
        Assert.False(EmbeddedSymbol.Same("broken", "{}"));
        Assert.True(EmbeddedSymbol.Same("broken", "broken"));
        Assert.False(EmbeddedSymbol.Same("""{ "a": 1, "a": 2 }""", """{ "a": 2 }"""));
    }

    [Fact]
    public void Write_RefusesASymbolFileThatIsNotJson() =>
        Assert.ThrowsAny<JsonException>(() => EmbeddedSymbol.Write("A", "{ broken", []));

    [Fact]
    public void Setting_IsOffByDefault_AlsoInOlderFiles()
    {
        Assert.False(SettingsSerializer.Deserialize("{}").UseFamilySymbols);
        Assert.True(SettingsSerializer.Deserialize(SettingsSerializer.Serialize(new UserSettings { UseFamilySymbols = true })).UseFamilySymbols);
    }
}

/// <summary>A symbol that travels: from the folder of one user into a family, and from there into a drawing.</summary>
public sealed class EmbeddedSymbolInDrawingTests : IDisposable
{
    private const string Symbol = """
        { "width": 60, "height": 40, "outlineColor": "#112233",
          "paths": [ { "data": "M -30 -20 L 30 -20 L 30 20 L -30 20 Z", "fill": "Body" } ],
          "ports": [ { "name": "in", "side": "Left" }, { "name": "out", "side": "Top" } ] }
        """;

    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sbplus-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private SymbolCatalog Folder(string links, string symbol = Symbol)
    {
        File.WriteAllText(Path.Combine(_folder, "Box.json"), symbol);
        File.WriteAllText(Path.Combine(_folder, FamilyLinks.FileName), links);
        return SymbolCatalog.Load(_folder);
    }

    private static SysNode Pump(string id, string? text, string type = "Small") => new()
    {
        Id = id, ElementId = id.GetHashCode(), Kind = NodeKind.Equipment, Name = id, Category = "Mechanical Equipment",
        Metadata = new Dictionary<string, object?>
        {
            [SymbolResolver.FamilyKey] = "Acme Pump", [SymbolResolver.FamilyTypeKey] = type, [SymbolResolver.EmbeddedSymbolKey] = text,
        },
    };

    private static SystemGraph Graph(params SysNode[] nodes) => new() { Discipline = Discipline.Piping, SystemTypeName = "CHW", Nodes = nodes, Edges = [] };

    private const string Links = """{ "families": [ { "family": "Acme Pump", "symbol": "Box", "connectors": [ { "id": 7, "port": "out" } ] } ] }""";

    [Fact]
    public void SymbolFromOneFolder_IsDrawnWithItsLinksWhereThatFolderIsMissing()
    {
        var text = Folder(Links).EmbeddedTextFor(_folder, "Acme Pump", "Small")!;
        var graph = Graph(Pump("p", text));

        var elsewhere = SymbolCatalog.BuiltIn.WithEmbedded(graph);
        var drawing = MsaglGraphAdapter.ToDrawingGraph(graph, new DisciplineSettings());
        SymbolComposer.Attach(drawing, graph, new DisciplineSettings(), elsewhere);

        var placement = Assert.IsType<SymbolPlacement>(drawing.FindNode("p").UserData);
        Assert.Equal(["in", "out"], placement.Glyph!.Ports.Select(p => p.Name));
        Assert.Equal((0x11, 0x22, 0x33), ((int)placement.Stroke.R, (int)placement.Stroke.G, (int)placement.Stroke.B));
        Assert.Equal("out", placement.Link!.PortFor(new EdgeEndpoint { ConnectorId = 7 }, null, placement.Glyph));
        Assert.Empty(elsewhere.Problems);
    }

    [Fact]
    public void CarriedSymbol_GoesBeforeTheFolder_WhichKeepsItsOwnSymbolOfTheSameName()
    {
        var folder = Folder(Links);
        var other = EmbeddedSymbol.Write("Box", Symbol.Replace("\"width\": 60", "\"width\": 80"), []);

        var catalog = folder.WithEmbedded(Graph(Pump("p", other)));

        var style = SymbolResolver.Resolve(Pump("p", other), new DisciplineSettings(), catalog);
        Assert.Equal(80, catalog.Get(style.Symbol)!.Width);
        Assert.Equal(60, catalog.Get("Box")!.Width);
        Assert.Equal(60, folder.Get(SymbolResolver.Resolve(Pump("p", other), new DisciplineSettings(), folder).Symbol)!.Width);
    }

    [Fact]
    public void TypesOfAFamily_CanCarryDifferentSymbolsOfTheSameName()
    {
        SysNode small = Pump("a", EmbeddedSymbol.Write("Box", Symbol, [])),
            large = Pump("b", EmbeddedSymbol.Write("Box", Symbol.Replace("\"width\": 60", "\"width\": 80"), []), "Large"),
            none = Pump("c", null, "Other");

        var catalog = SymbolCatalog.BuiltIn.WithEmbedded(Graph(small, large, none));

        double? Width(SysNode node) => catalog.Get(SymbolResolver.Resolve(node, new DisciplineSettings(), catalog).Symbol)?.Width;
        Assert.Equal(60, Width(small));
        Assert.Equal(80, Width(large));
        Assert.Null(SymbolResolver.LinkOf(none, catalog));
    }

    [Fact]
    public void BrokenText_FallsBackToTheFolder_AndIsReported()
    {
        var graph = Graph(Pump("p", "{ nonsense"));

        var catalog = Folder(Links).WithEmbedded(graph);

        Assert.Equal("Box", SymbolResolver.Resolve(graph.Nodes[0], new DisciplineSettings(), catalog).Symbol);
        Assert.Contains("Acme Pump", Assert.Single(catalog.Problems));
    }

    [Fact]
    public void WithoutCarriedSymbols_TheCatalogStaysTheSame()
    {
        var catalog = Folder(Links);
        Assert.Same(catalog, catalog.WithEmbedded(Graph(Pump("p", null))));
    }

    [Fact]
    public void TextFor_ABuiltInSymbolWorks_APictureIsRefused_AndNoLinkGivesNone()
    {
        var builtIn = Folder("""{ "families": [ { "family": "Acme Pump", "symbol": "Pump" } ] }""").EmbeddedTextFor(_folder, "Acme Pump", null);
        Assert.Equal(EmbeddedSymbolState.Usable, EmbeddedSymbolChecker.Check(builtIn).State);

        File.WriteAllBytes(Path.Combine(_folder, "p.png"), [1]);
        var picture = Folder(Links, """{ "width": 10, "height": 10, "images": [ { "file": "p.png" } ] }""");
        Assert.Contains("picture", Assert.Throws<FormatException>(() => picture.EmbeddedTextFor(_folder, "Acme Pump", null)).Message);
        Assert.Null(picture.EmbeddedTextFor(_folder, "Other", null));
    }

    [Fact]
    public void AnotherCarriedSymbol_IsAReasonToRedraw()
    {
        var text = EmbeddedSymbol.Write("Box", Symbol, []);
        Assert.True(SystemGraphComparer.DrawsTheSame(Graph(Pump("p", text)), Graph(Pump("p", text))));
        Assert.False(SystemGraphComparer.DrawsTheSame(Graph(Pump("p", text)), Graph(Pump("p", null))));
    }
}
