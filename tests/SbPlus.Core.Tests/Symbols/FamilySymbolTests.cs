using System.Text.Json;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public class FamilySymbolTests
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

    private static string Text(string symbol = Chiller, params ConnectorLink[] links) => FamilySymbol.Write("AcmeChiller", symbol, links);

    private static string Raw(string symbol, string connectors = "[]", string version = "1", string name = "\"A\"") =>
        $$"""{ "version": {{version}}, "name": {{name}}, "symbol": {{symbol}}, "connectors": {{connectors}} }""";

    private const string Small = """{ "width": 10, "height": 10, "paths": [ { "data": "M 0 0 L 1 1" } ], "ports": [ { "name": "a", "side": "Left" } ] }""";

    [Fact]
    public void WrittenSymbol_ReadsBackWhole()
    {
        var check = FamilySymbolChecker.Check(Text(Chiller, Supply, Return));

        Assert.Equal(FamilySymbolState.Usable, check.State);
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
        var symbol = FamilySymbolChecker.Check(Text(Chiller, Supply, Return)).Symbol!;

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
        var check = FamilySymbolChecker.Check(text);

        Assert.Equal(FamilySymbolState.None, check.State);
        Assert.Empty(check.Problems);
    }

    [Fact]
    public void NewerVersion_IsToldApart_EvenWithUnknownFields()
    {
        var check = FamilySymbolChecker.Check("""{ "version": 2, "layers": [], "symbol": 5 }""");

        Assert.Equal(FamilySymbolState.TooNew, check.State);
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
        var check = FamilySymbolChecker.Check(text);

        Assert.True(check.State == FamilySymbolState.Broken, what);
        Assert.Null(check.Symbol);
        Assert.NotEmpty(Assert.Single(check.Problems));
    }

    [Theory]
    [InlineData("""{ "file": "valve.png" }""")]
    [InlineData("""{ "typeImage": true }""")]
    [InlineData("""{ "file": "..\\..\\secret.png" }""")]
    public void Picture_CannotBeCarried_AndTheMessageSaysSo(string image)
    {
        var check = FamilySymbolChecker.Check(Text($$"""{ "width": 10, "height": 10, "Images": [ {{image}} ] }"""));

        Assert.Equal(FamilySymbolState.Broken, check.State);
        Assert.Contains("has a picture", check.Problems.Single());
    }

    [Fact]
    public void TooLongText_IsNotRead()
    {
        var check = FamilySymbolChecker.Check(Text() + new string(' ', FamilySymbol.MaxLength));

        Assert.Equal(FamilySymbolState.Broken, check.State);
        Assert.Contains("too large", check.Problems.Single());
    }

    [Fact]
    public void BadLinks_AreLeftOut_AndTheRestStays()
    {
        var check = FamilySymbolChecker.Check(Raw(Small, """
            [ { "id": 1, "port": "A" }, { "id": 1, "port": "a" }, { "id": 2, "port": "gone" }, { "port": "a" }, { "id": 4 }, null, 7,
              { "id": -1, "port": "a" }, { "id": -1, "port": "a" } ]
            """));

        Assert.Equal(FamilySymbolState.Usable, check.State);
        Assert.Equal([1, -1, -1], check.Symbol!.Connectors.Select(c => c.Id));
        Assert.Equal(6, check.Problems.Count);
        Assert.Contains(check.Problems, p => p.Contains("linked twice"));
        Assert.Contains(check.Problems, p => p.Contains("\"gone\""));
    }

    [Fact]
    public void LinkWithoutItsConnector_IsReported_ButKept()
    {
        var check = FamilySymbolChecker.Check(Text(Chiller, Supply, Return), [(new EdgeEndpoint { ConnectorId = 2 }, "SupplyHydronic")]);

        Assert.Equal(FamilySymbolState.Usable, check.State);
        Assert.Equal(2, check.Symbol!.Connectors.Count);
        Assert.Contains("\"chwr\"", check.Problems.Single());
    }

    [Fact]
    public void ConnectorWithANewId_IsFoundAgainByItsSystem()
    {
        var check = FamilySymbolChecker.Check(Text(Chiller, Return), [(new EdgeEndpoint { ConnectorId = 9 }, "ReturnHydronic")]);

        Assert.Empty(check.Problems);
    }

    [Fact]
    public void Same_LooksAtTheMeaning()
    {
        Assert.True(FamilySymbol.Same("""{ "a": 1, "b": [1, 2] }""", """{"b":[1,2],"a":1}"""));
        Assert.False(FamilySymbol.Same("""{ "a": [1, 2] }""", """{ "a": [2, 1] }"""));
        Assert.False(FamilySymbol.Same("broken", "{}"));
        Assert.True(FamilySymbol.Same("broken", "broken"));
        Assert.False(FamilySymbol.Same("""{ "a": 1, "a": 2 }""", """{ "a": 2 }"""));
    }

    [Fact]
    public void Write_RefusesASymbolFileThatIsNotJson() =>
        Assert.ThrowsAny<JsonException>(() => FamilySymbol.Write("A", "{ broken", []));

    [Fact]
    public void Setting_IsOffByDefault_AlsoInOlderFiles()
    {
        Assert.False(SettingsSerializer.Deserialize("{}").UseFamilySymbols);
        Assert.True(SettingsSerializer.Deserialize(SettingsSerializer.Serialize(new UserSettings { UseFamilySymbols = true })).UseFamilySymbols);
    }
}
