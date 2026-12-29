using SbPlus.Core.Model;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

public sealed class SymbolSessionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sbplus-session").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Unit = """
        {
          "width": 60, "height": 40, "hideLabel": true,
          "paths": [ { "data": "M -30 -20 L 30 -20 L 30 20 L -30 20 Z", "fill": "Body" }, { "data": "M -10 0 A 10 10 0 1 1 10 0" } ],
          "ports": [ { "name": "s", "side": "Left", "at": -5, "system": "SupplyHydronic" }, { "name": "r", "side": "Right", "wide": false }, { "side": "Top" } ],
          "texts": [ { "text": "{Mark}", "y": 10, "size": 7 } ],
          "anchors": { "bus": [ 5, -20 ] }
        }
        """;

    private string PathOf(string file) => Path.Combine(_folder, file);

    private SymbolSession Session(params (string Name, string Text)[] files)
    {
        foreach (var (name, text) in files) File.WriteAllText(PathOf(name), text);
        return new SymbolSession(_folder, SymbolCatalog.Load(_folder));
    }

    private SymbolSession Opened(params FamilyLink[] links)
    {
        if (links.Length > 0) new FamilyLinks(links).Save(_folder);
        var session = Session(("Unit.json", Unit));
        session.Open("Unit");
        return session;
    }

    private static readonly Action<PixelImage, string> WritePng = (p, path) => File.WriteAllText(path, $"png {p.Width}x{p.Height}");

    private static PixelImage Square(int width = 200, int height = 100) =>
        PictureImportTests.Picture(width, height, (x, y) => x >= width / 4 && x < width * 3 / 4 && y >= height / 4 && y < height * 3 / 4 ? 0xFF000000 : 0xFFFFFFFF);

    private static FamilyConnector Connector(int id, string? system, double x, PortFlow flow = PortFlow.Any) =>
        new(id, $"c{id}", system, flow, new Vector3(x, 0, 0), new Vector3(x < 0 ? -1 : 1, 0, 0));

    private static FamilyDetails Family(params FamilyConnector[] connectors) => new("Acme", "Big", ["Big", "Small"], connectors, 1);

    private static FamilyDetails TwoPipes(int first = 1, int second = 2) =>
        Family(Connector(first, "SupplyHydronic", -1), Connector(second, "ReturnHydronic", 1));

    private string[] Files() => Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

    // ------------------------------------------------------------ starting points

    [Fact]
    public void Opening_IsNoChange_AndNamesThePointsWithoutAName()
    {
        var session = Opened();
        Assert.Equal((false, false, "Unit", null), (session.IsDirty, session.CanUndo, session.Name, session.Problem));
        Assert.Equal(["s", "r", "port 1"], session.Glyph.Ports.Select(p => p.Name));
        Assert.Throws<FormatException>(() => session.Open("Nothing"));
        Assert.Equal("Unit", session.Name);
    }

    [Fact]
    public void ANewSymbol_IsNamedAfterItsFamily_WithoutAnUndoStep()
    {
        var session = Opened();
        session.NewBlank("Acme: 2/3");
        Assert.Equal(("Acme- 2-3", false), (session.Name, session.CanUndo));
        session.NewBlank("Unit");
        Assert.Equal("Unit 2", session.Name);
        session.Open("Pump", "Unit");
        Assert.Equal(("Unit 2", false), (session.Name, session.CanUndo));
    }

    [Fact]
    public void EveryBuiltInSymbol_CanBeCopiedAndSaved()
    {
        var session = Session();
        foreach (var name in SymbolCatalog.BuiltIn.Names.Where(n => SymbolCatalog.BuiltIn.Get(n) is not null))
        {
            session.Open(name);
            Assert.Equal((true, $"{name} 2", null), (session.IsDirty, session.Name, session.Problem));
            session.Resize(session.Glyph.Width * 2, session.Glyph.Height * 3, false);
            session.Save(WritePng);
        }

        var catalog = SymbolCatalog.Load(_folder);
        Assert.Empty(catalog.Problems);
        var valve = SymbolCatalog.BuiltIn.Get("Pump")!;
        Assert.Equal((valve.Width * 2, valve.Ports.Count), (catalog.Get("Pump 2")!.Width, catalog.Get("Pump 2")!.Ports.Count));
    }

    [Fact]
    public void Blank_IsAFrame_UnderANameThatIsFree()
    {
        var session = Session(("Symbol.json", Unit), ("Symbol 2.png", "x"));
        session.NewBlank();
        Assert.Equal(("Symbol 3", 90, 60, false), (session.Name, session.Glyph.Width, session.Glyph.Height, session.IsDirty));
        session.Save(WritePng);
        Assert.Contains("Symbol 3.json", Files());
    }

    [Theory]
    [InlineData("chiller", "chiller 2")]
    [InlineData("Unit", "Unit 2")]
    [InlineData("a/b:c. ", "a-b-c")]
    [InlineData("CON", "CON symbol")]
    [InlineData("Plain", "Plain symbol")]
    [InlineData("nul.x", "Symbol")]
    [InlineData("  ", "Symbol")]
    public void ANewName_NeverReplacesAFileOrABuiltIn(string name, string expected)
    {
        var session = Session(("Unit.json", Unit));
        session.NewFromPicture(name, Square(), false);
        Assert.Equal((expected, null), (session.Name, session.Problem));
    }

    [Theory]
    [InlineData("a?b", "may not contain")]
    [InlineData("a\tb", "may not contain")]
    [InlineData("", "needs a name")]
    [InlineData("a.", "end with")]
    [InlineData("a ", "end with")]
    [InlineData("com1", "Windows")]
    [InlineData("LPT9.old", "Windows")]
    [InlineData("plain", "reserved")]
    [InlineData("Unit", "already a symbol")]
    [InlineData("Unit 9", null)]
    [InlineData("Pump", null)]
    public void Problem_NamesWhatIsWrongWithTheName(string name, string? problem)
    {
        var session = Session(("Unit.json", Unit));
        session.Name = name;
        if (problem is null) Assert.Null(session.Problem);
        else
        {
            Assert.Contains(problem, session.Problem);
            Assert.Throws<FormatException>(() => session.Save(WritePng));
            Assert.Equal(["Unit.json"], Files());
        }
    }

    // ------------------------------------------------------------ undo

    [Fact]
    public void EveryChange_CanBeUndoneAndRedone()
    {
        var session = Opened();
        session.SetFamily(TwoPipes(), false);
        var events = 0;
        session.Changed += () => events++;
        var steps = new Action[]
        {
            () => session.Resize(120, 40, false), () => session.SetColors("#102030", null), () => session.SetCanRotate(false),
            () => session.AddPort(0, 0, Side.Top), () => session.MovePort(0, 1, 2), () => session.EditPort(1, session.Glyph.Ports[1] with { Name = "x" }),
            () => session.Link(0, "x"), () => session.RemovePort(1), () => session.LinkByRule(), () => session.ClearLinks(),
            () => session.ReplacePicture(Square(), false), () => session.SetPictureOptions(new PictureOptions(false, null, 0, false)),
        };
        string Look() => SymbolFile.Write(session.Glyph) + string.Join(",", session.LinkedPorts) + session.PictureOptions;
        var looks = new List<string> { Look() };
        foreach (var step in steps)
        {
            step();
            looks.Add(Look());
            Assert.True(session.IsDirty);
        }

        Assert.Equal(steps.Length, events);
        for (var i = steps.Length - 1; i >= 0; i--)
        {
            session.Undo();
            Assert.Equal(looks[i], Look());
        }

        Assert.Equal((false, false), (session.CanUndo, session.IsDirty));
        foreach (var look in looks.Skip(1))
        {
            session.Redo();
            Assert.Equal(look, Look());
        }

        Assert.False(session.CanRedo);
    }

    [Fact]
    public void TypingAName_IsOneChange_AndTheSameValueIsNone()
    {
        var session = Opened();
        foreach (var name in new[] { "U", "Un", "Unx" }) session.Name = name;
        session.Undo();
        Assert.Equal(("Unit", false), (session.Name, session.CanUndo));
        session.SetCanRotate(true);
        session.SetColors(null, null);
        session.Resize(60, 40, true);
        Assert.False(session.IsDirty);
    }

    // ------------------------------------------------------------ size and pictures

    [Fact]
    public void Resize_MovesEverythingAlong()
    {
        var session = Opened();
        session.Resize(120, 40, keepProportions: true);
        var glyph = session.Glyph;
        Assert.Equal((120, 80), (glyph.Width, glyph.Height));
        Assert.Equal([(-60, -10), (60, 0), (0, -40)], glyph.Ports.Select(p => (p.X, p.Y)));
        Assert.Equal("M -20 0 A 20 20 0 1 1 20 0", glyph.Paths[1].Data);
        Assert.Equal((20, 7), (glyph.Texts[0].Y, glyph.Texts[0].Size));
        Assert.Equal((10, -40), glyph.Anchors["bus"]);
        session.Resize(120, 40, keepProportions: false);
        Assert.Equal("M -20 0 A 20 10 0 1 1 20 0", session.Glyph.Paths[1].Data);
        session.Resize(-5, 1e9, false);
        Assert.Equal((1, 2000), (session.Glyph.Width, session.Glyph.Height));
    }

    [Fact]
    public void ASlantedArc_IsStretchedExactly()
    {
        const string arc = "M 20 0 A 20 10 30 0 1 0 15";
        var points = new List<GlyphOutline.Piece>();
        GlyphOutline.AddPath(points, arc, 0, 0);
        var stretched = new List<GlyphOutline.Piece>();
        GlyphOutline.AddPath(stretched, PathScale.Apply(arc, 2, 0.5), 0, 0);
        // Both run along the same curve, so every point of one is close to the other.
        Assert.All(points, p => Assert.True(stretched.Min(s =>
        {
            var (x, y) = PictureImport.Nearest((2 * p.X2, 0.5 * p.Y2), (s.X1, s.Y1), (s.X2, s.Y2));
            return Math.Abs(x - 2 * p.X2) + Math.Abs(y - 0.5 * p.Y2);
        }) < 0.1));
    }

    [Fact]
    public void APicture_GivesTheSizeTheOutlineAndTheFile()
    {
        var session = Session();
        session.NewFromPicture("Vessel", Square(), false);
        Assert.Equal((90, 45), (session.Glyph.Width, session.Glyph.Height));
        Assert.Equal("M -22.5 -11.25 L 22.5 -11.25 L 22.5 11.25 L -22.5 11.25 Z", session.Glyph.Outline);
        Assert.Equal((true, true), (session.IsDirty, session.PictureOptions!.Recolor));
        Assert.Equal(0, session.Picture!.Bgra[3]);
        session.AddPort(-45, 0, Side.Left);

        session.Save(WritePng);
        Assert.Equal(["Vessel.json", "Vessel.png"], Files());
        Assert.Equal((false, PathOf("Vessel.png")), (session.IsDirty, session.Glyph.Images[0].File));
        var read = SymbolCatalog.Load(_folder).Get("Vessel")!;
        Assert.Equal(session.Glyph.Images, read.Images);
        Assert.True(read.Images[0].Recolor);

        // Saving again may replace its own picture.
        session.SetPictureOptions(session.PictureOptions with { Recolor = false });
        session.Save(WritePng);
        Assert.False(SymbolCatalog.Load(_folder).Get("Vessel")!.Images[0].Recolor);
        Assert.Equal(["Vessel.json", "Vessel.png"], Files());
    }

    [Fact]
    public void APictureInABoxOfAnotherShape_KeepsItsProportions_ThereAndBack()
    {
        var session = Session();
        session.NewFromPicture("Vessel", Square(), false);
        session.AddPort(0, -22.5, Side.Top);
        session.Resize(90, 22.5, false);
        Assert.Equal((45, 22.5, -11.25), (session.Glyph.Images[0].Width, session.Glyph.Images[0].Height, session.Glyph.Ports[0].Y));
        session.Resize(90, 90, false);
        Assert.Equal((90, 45, -22.5), (session.Glyph.Images[0].Width, session.Glyph.Images[0].Height, session.Glyph.Ports[0].Y));
        Assert.Equal(PictureImport.Outline(session.Picture!, 90, 90), session.Glyph.Outline);
    }

    [Fact]
    public void ReplacingTheDrawing_KeepsThePointsAtTheSamePlace()
    {
        var session = Opened();
        session.ReplacePicture(Square(100, 100), false);
        Assert.Equal((60, 60, 0), (session.Glyph.Width, session.Glyph.Height, session.Glyph.Paths.Count));
        Assert.Equal([(-30, -7.5), (30, 0), (0, -30)], session.Glyph.Ports.Select(p => (p.X, p.Y)));
        Assert.Single(session.Glyph.Texts);
        session.SetPictureOptions(new PictureOptions(true, null, 1, false));
        Assert.Contains("Nothing of the picture", session.Problem);
    }

    [Fact]
    public void APictureOfAnotherSymbol_IsNeverOverwritten()
    {
        var session = Session(("Vessel.png", "theirs"), ("Other.json", """{ "width": 9, "height": 9, "images": [ { "file": "Vessel.png" } ] }"""));
        session.NewFromPicture("Vessel", Square(), false);
        Assert.Equal("Vessel 2", session.Name);
        session.Name = "Vessel";
        Assert.Contains("Vessel.png", session.Problem);

        // Also when the symbol itself uses the picture too.
        File.WriteAllText(PathOf("Vessel.json"), File.ReadAllText(PathOf("Other.json")));
        session = Session();
        session.Open("Vessel");
        Assert.Null(session.Problem);
        session.ReplacePicture(Square(), false);
        Assert.Contains("Vessel.png", session.Problem);
        Assert.Equal("theirs", File.ReadAllText(PathOf("Vessel.png")));
    }

    [Theory]
    [InlineData("\"K\\u00FChler.png\"")]
    [InlineData("\"./kühler.PNG\"")]
    public void APictureThatABrokenSymbolFileUses_IsNotOverwritten(string file)
    {
        var session = Session(
            ("Kühler.png", "theirs"), ("Kühler.json", """{ "width": 9, "height": 9, "images": [ { "file": "Kühler.png" } ] }"""),
            ("Bad.json", $$"""{ "width": 0, "images": [ { "file": {{file}} } ] }"""));
        session.Open("Kühler");
        session.ReplacePicture(Square(), false);
        Assert.Contains("Kühler.png", session.Problem);

        File.WriteAllText(PathOf("Bad.json"), """{ "width": 0, "images": [ { "file": "Old Kühler.png" } ] }""");
        session.Save(WritePng);
        Assert.Equal("png 200x100", File.ReadAllText(PathOf("Kühler.png")));
    }

    [Fact]
    public void ASymbolChangedElsewhere_IsNotOverwritten()
    {
        var session = Opened();
        session.SetCanRotate(false);
        session.Save(WritePng);
        session.SetCanRotate(true);
        Assert.Null(session.Problem); // What was saved here is no change by others.

        var theirs = Unit.Replace("60", "80");
        File.WriteAllText(PathOf("Unit.json"), theirs);
        Assert.Throws<FormatException>(() => session.Save(WritePng));
        Assert.Contains("changed outside this window", session.Problem);
        Assert.Equal(theirs, File.ReadAllText(PathOf("Unit.json")));

        session.Name = "Mine";
        session.Save(WritePng);
        Assert.Equal(["Mine.json", "Unit.json"], Files());
    }

    [Fact]
    public void Notice_TellsWhatElseSavingChanges()
    {
        var session = Opened(new FamilyLink("Acme", "Pump"));
        Assert.Null(session.Notice);
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        Assert.Contains("Acme this symbol in place of Pump", session.Notice);
        session.Save(WritePng);
        session.Link(1, "r");
        Assert.Null(session.Notice);

        session.Name = "pump";
        Assert.Contains("built-in symbol pump", session.Notice);
        Assert.Null(session.Problem);

        File.WriteAllText(PathOf("Unit.json"), Unit + "// mine");
        session.Open("Unit");
        Assert.Contains("comments in Unit.json", session.Notice);
    }

    [Fact]
    public void Notice_TellsWhenAFamilyMoves_ToAVariantOrForOneType()
    {
        var session = Opened(new FamilyLink("Acme", "Unit"), new FamilyLink("Second", "Pump"));
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        Assert.Null(session.Notice);
        session.Name = "Variant";
        Assert.Contains("Acme this symbol in place of Unit", session.Notice);

        session.Open("Unit");
        session.SetFamily(TwoPipes() with { Name = "Second" }, true);
        session.Link(0, "s");
        Assert.Contains("Second, type Big this symbol in place of Pump", session.Notice);
    }

    [Fact]
    public void Notice_TellsWhenCommentsInTheLinksAreLost()
    {
        File.WriteAllText(PathOf(FamilyLinks.FileName), """{ "families": [ { "family": "Acme", "symbol": "Unit" }, ] } // mine""");
        var session = Opened();
        session.SetCanRotate(false);
        Assert.Null(session.Notice);
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        Assert.Contains($"comments in {FamilyLinks.FileName}", session.Notice);
        session.Save(WritePng);
        session.Link(1, "r");
        Assert.Null(session.Notice);
    }

    [Fact]
    public void SavingUnderANewName_CopiesTheOwnPicture()
    {
        var session = Session(("Vessel.png", "mine"), ("Vessel.json", """{ "width": 9, "height": 9, "images": [ { "file": "Vessel.png" } ] }"""));
        session.Open("Vessel");
        session.Name = "Vessel B";
        session.Save(WritePng);
        Assert.Equal(["Vessel B.json", "Vessel B.png", "Vessel.json", "Vessel.png"], Files());
        Assert.Equal(PathOf("Vessel B.png"), SymbolCatalog.Load(_folder).Get("Vessel B")!.Images[0].File);
    }

    // ------------------------------------------------------------ connection points

    [Theory]
    [InlineData(-28, 3, -30, 0, Side.Left)] // The middle of a side.
    [InlineData(29, 18, 30, 20, Side.Right)] // A corner.
    [InlineData(14, -18, 14, -20, Side.Top)] // Anywhere on a line.
    [InlineData(1, 2, 0, 0, Side.Top)] // The centre.
    [InlineData(20, 6, 20, 6, Side.Right)] // Nothing near.
    [InlineData(99, 9, 30, 9, Side.Right)] // Outside.
    public void Snap_FindsWhatTheClickMeans(double x, double y, double toX, double toY, Side side) =>
        Assert.Equal((toX, toY, side), Opened().Snap(x, y, 4));

    [Fact]
    public void Snap_FollowsTheOutlineOfAPicture()
    {
        var session = Session();
        session.NewFromPicture("Vessel", Square(), false);
        Assert.Equal((-22.5, 5, Side.Left), session.Snap(-24, 5, 3));
        Assert.Equal((-22.5, 0, Side.Left), session.Snap(-24, 1, 3));
    }

    [Fact]
    public void Points_GetFreeNames_AndStayInside()
    {
        var session = Opened();
        Assert.Equal(3, session.AddPort(500, 3, Side.Right));
        Assert.Equal(new GlyphPort(30, 3, Side.Right, Name: "port 2"), session.Glyph.Ports[3]);
        session.MovePort(3, 0, -500);
        Assert.Equal((0, -20), (session.Glyph.Ports[3].X, session.Glyph.Ports[3].Y));
        Assert.Throws<FormatException>(() => session.EditPort(3, session.Glyph.Ports[3] with { Name = "S" }));
        Assert.Throws<FormatException>(() => session.EditPort(3, session.Glyph.Ports[3] with { Name = " " }));
    }

    [Fact]
    public void AMovedPoint_ChangesToTheNearestSide_UnlessTheUserChoseAnother()
    {
        var session = Session();
        var port = session.AddPort(-45, 0, Side.Left);
        session.MovePort(port, 0, -30);
        Assert.Equal(Side.Top, session.Glyph.Ports[port].Side);
        session.EditPort(port, session.Glyph.Ports[port] with { Side = Side.Right });
        session.MovePort(port, -40, 0);
        Assert.Equal(Side.Right, session.Glyph.Ports[port].Side);
    }

    [Fact]
    public void FieldsTheWindowDoesNotEdit_SurviveSaving()
    {
        var session = Opened();
        session.AddPort(1.5, 2, Side.Bottom);
        session.Save(WritePng);
        var before = SymbolFile.Parse(Unit, _folder);
        var after = SymbolCatalog.Load(_folder).Get("Unit")!;
        Assert.Equal(before.Texts, after.Texts);
        Assert.Equal(before.Anchors, after.Anchors);
        Assert.Equal(before.Paths, after.Paths);
        Assert.Equal((true, false), (after.HideDefaultLabel, after.Ports[1].Wide!.Value));
        Assert.Equal(new GlyphPort(1.5, 2, Side.Bottom, Name: "port 2"), after.Ports[3]);
    }

    // ------------------------------------------------------------ links

    [Fact]
    public void Links_AreSavedForTheFamilyOrTheType()
    {
        var session = Opened();
        session.SetFamily(TwoPipes(), false);
        Assert.False(session.IsDirty);
        session.Link(0, "S");
        session.Link(1, "r");
        session.Link(0, "r"); // Takes it from the other connector.
        Assert.Equal(["r", null], session.LinkedPorts);
        session.SetFamily(TwoPipes(), true);
        Assert.Equal(["r", null], session.LinkedPorts);
        session.Link(0, null);
        session.Link(1, "s");
        session.Save(WritePng);
        Assert.Equal([null, "s"], session.LinkedPorts);

        var links = FamilyLinks.Load(_folder);
        Assert.Equal(("Unit", "r"), (links.Find("Acme", "Small")!.Symbol, links.Find("Acme", "Small")!.Connectors.Single().Port));
        var own = links.Find("Acme", "Big")!.Connectors.Single();
        Assert.Equal(new ConnectorLink(2, "s", "c2", "ReturnHydronic", new(1, 0, 0), new(1, 0, 0)), own);
    }

    [Fact]
    public void AFamily_IsOnlyAssignedWhenItsLinksChanged()
    {
        var session = Opened(new FamilyLink("Acme", "Other") { Connectors = [new(1, "s")] });
        session.SetFamily(TwoPipes(), false);
        Assert.Equal([null, null], session.LinkedPorts);
        session.SetCanRotate(false);
        session.ClearLinks();
        session.Save(WritePng);
        Assert.Equal("Other", FamilyLinks.Load(_folder).Find("Acme", null)!.Symbol);
        session.Link(0, "s");
        session.Save(WritePng);
        Assert.Equal("Unit", FamilyLinks.Load(_folder).Find("Acme", null)!.Symbol);
    }

    [Fact]
    public void RenamedAndRemovedPoints_AreFollowedByEveryFamily()
    {
        FamilyLink Linked(string family) => new(family, "Unit") { Connectors = [new(1, "s"), new(2, "r")] };
        var session = Opened(Linked("Acme"), Linked("Second"), new FamilyLink("Third", "Else") { Connectors = [new(1, "s")] });
        session.SetFamily(TwoPipes(), false);
        session.EditPort(0, session.Glyph.Ports[0] with { Name = "supply" });
        session.RemovePort(1);
        Assert.Equal(["supply", null], session.LinkedPorts);

        // Another symbol takes no families along.
        session.Name = "Unit B";
        Assert.Null(session.Problem);
        session.Save(WritePng);
        Assert.All(FamilyLinks.Load(_folder).Families, l => Assert.NotEqual("Unit B", l.Symbol));

        session.Open("Unit");
        session.EditPort(0, session.Glyph.Ports[0] with { Name = "supply" });
        session.RemovePort(1);
        session.Save(WritePng);
        var links = FamilyLinks.Load(_folder);
        Assert.All(new[] { "Acme", "Second" }, f => Assert.Equal("supply", links.Find(f, null)!.Connectors.Single().Port));
        Assert.Equal("s", links.Find("Third", null)!.Connectors.Single().Port);
    }

    [Fact]
    public void LinksOthersMadeMeanwhile_AreKept_AndABrokenFileIsNotTouched()
    {
        var session = Opened();
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        new FamilyLinks([new FamilyLink("Theirs", "Pump")]).Save(_folder);
        session.Save(WritePng);
        Assert.Equal(["Theirs", "Acme"], FamilyLinks.Load(_folder).Families.Select(l => l.Family));

        File.WriteAllText(PathOf(FamilyLinks.FileName), "{ broken");
        var symbol = File.ReadAllText(PathOf("Unit.json"));
        session.SetCanRotate(false);
        session.Link(1, "r");
        Assert.StartsWith(FamilyLinks.FileName, session.Problem);
        Assert.Throws<FormatException>(() => session.Save(WritePng));
        Assert.Equal("{ broken", File.ReadAllText(PathOf(FamilyLinks.FileName)));
        Assert.Equal(symbol, File.ReadAllText(PathOf("Unit.json")));
        session.Undo(); // Without link changes, the symbol can be saved.
        session.Save(WritePng);
        Assert.Equal("{ broken", File.ReadAllText(PathOf(FamilyLinks.FileName)));
    }

    [Fact]
    public void WhenOneFileFails_NoneIsChanged()
    {
        var session = Opened();
        var symbol = File.ReadAllText(PathOf("Unit.json"));
        session.ReplacePicture(Square(), false);
        Assert.Throws<IOException>(() => session.Save((_, path) =>
        {
            File.WriteAllText(path, "half");
            throw new IOException("full");
        }));
        Assert.Equal(["Unit.json"], Files());
        Assert.True(session.IsDirty);

        // A folder in the way of the last file, after the others were put in place.
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        Directory.CreateDirectory(PathOf(FamilyLinks.FileName));
        Assert.ThrowsAny<Exception>(() => session.Save(WritePng));
        Assert.Equal(["Unit.json"], Files());
        Assert.Equal(symbol, File.ReadAllText(PathOf("Unit.json")));
    }

    [Fact]
    public void LinkByRule_LinksWhatIsClear_AndLeavesTheRest()
    {
        var session = Session();
        foreach (var (system, flow) in new (string?, PortFlow)[]
                 { ("SupplyHydronic", PortFlow.In), ("SupplyHydronic", PortFlow.Out), ("ReturnHydronic", PortFlow.Any), (null, PortFlow.Any) })
        {
            var i = session.AddPort(0, 0, Side.Top);
            session.EditPort(i, session.Glyph.Ports[i] with { System = system, Flow = flow });
        }

        session.SetFamily(Family(
            Connector(1, "SupplyHydronic", -1, PortFlow.Out), Connector(2, "SupplyHydronic", -2, PortFlow.In), // By flow.
            Connector(3, "ReturnHydronic", 1), Connector(4, "ReturnHydronic", 2), // Two for one point.
            Connector(5, "Sanitary", 3)), false);
        session.LinkByRule();
        Assert.Equal(["port 2", "port 1", null, null, "port 4"], session.LinkedPorts);
        session.Link(2, "port 3");
        session.LinkByRule();
        Assert.Null(session.LinkedPorts[3]);
        session.Undo();
        session.Undo();
        Assert.All(session.LinkedPorts, Assert.Null);
    }

    [Fact]
    public void ConnectorsWithoutIds_AreLinkedByPlace_AndKeepAnIdThatWasKnown()
    {
        var unknown = FamilyConnector.UnknownId;
        var session = Opened();
        session.SetFamily(TwoPipes(unknown, unknown), false);
        session.LinkByRule();
        Assert.Equal(["s", null], session.LinkedPorts); // "r" and "port 1" both suit the other one.
        session.Link(1, "r");
        Assert.Equal(["s", "r"], session.LinkedPorts);
        session.Save(WritePng);

        // The drawing finds them by place, then by system, and never by the id.
        var link = FamilyLinks.Load(_folder).Find("Acme", null)!;
        EdgeEndpoint End(int id, double x) => new() { ConnectorId = id, LocalOrigin = new(x, 0, 0), LocalNormal = new(Math.Sign(x), 0, 0) };
        Assert.Equal("s", link.PortFor(End(7, -1), null, session.Glyph));
        Assert.Equal("r", link.PortFor(End(8, 1), null, session.Glyph));
        Assert.Equal("r", link.PortFor(End(8, 5), "ReturnHydronic", session.Glyph));
        Assert.Null(link.PortFor(End(unknown, 5), null, session.Glyph));

        session.SetFamily(TwoPipes(7, 8), false);
        Assert.Equal(["s", "r"], session.LinkedPorts);
        session.Link(0, "port 1");
        session.SetFamily(TwoPipes(unknown, unknown), false);
        session.Link(0, "s");
        session.Save(WritePng);
        Assert.Equal([(unknown, "r"), (7, "s")], FamilyLinks.Load(_folder).Find("Acme", null)!.Connectors.Select(c => (c.Id, c.Port)));
    }

    // ------------------------------------------------------------ others who change the same folder

    [Fact]
    public void ALinkFileWithOneMistake_IsNotWrittenOver()
    {
        const string text = """{ "families": [ { "family": "Theirs" }, { "family": "Other", "symbol": "Pump" } ] }""";
        File.WriteAllText(PathOf(FamilyLinks.FileName), text);
        var session = Opened();
        session.SetFamily(TwoPipes(), false);
        session.Link(0, "s");
        Assert.Throws<FormatException>(() => session.Save(WritePng));
        Assert.Equal(text, File.ReadAllText(PathOf(FamilyLinks.FileName)));
    }

    private FamilyLink OnDisk(string family, string? type = null) => FamilyLinks.Load(_folder).Families.Single(l => l.IsFor(family, type));

    private void SaveLinks(params FamilyLink[] links) => new FamilyLinks(links).Save(_folder);

    private static FamilyLink LinkedTo(string family, params (int Id, string Port)[] connectors) =>
        new(family, "Unit") { Connectors = connectors.Select(c => new ConnectorLink(c.Id, c.Port)).ToList() };

    private static List<(int, string)> Pairs(FamilyLink link) => link.Connectors.Select(c => (c.Id, c.Port)).ToList();

    [Fact]
    public void Links_AreReadWhenASymbolIsOpened_NotFromTheCatalog()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")));
        session.SetFamily(TwoPipes(), false);
        SaveLinks(LinkedTo("Acme", (1, "s"), (2, "r")));
        session.Open("Unit");
        Assert.Equal(["s", "r"], session.LinkedPorts);

        File.WriteAllText(PathOf(FamilyLinks.FileName), "{ broken");
        session.Open("Unit");
        Assert.Null(session.Problem);
        session.Link(0, "r");
        Assert.StartsWith(FamilyLinks.FileName, session.Problem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARenamedOrRemovedPoint_ChangesTheLinksThatAreOnDiskByThen(bool remove)
    {
        var session = Opened(LinkedTo("G", (1, "s")));
        SaveLinks(LinkedTo("G", (1, "s"), (2, "r")), LinkedTo("New", (5, "S")), new FamilyLink("Moved", "Else") { Connectors = [new(1, "s")] });
        if (remove) session.RemovePort(0);
        else session.EditPort(0, session.Glyph.Ports[0] with { Name = "c" });
        session.Save(WritePng);
        Assert.Equal(remove ? [(2, "r")] : [(1, "c"), (2, "r")], Pairs(OnDisk("G")));
        Assert.Equal(remove ? [] : [(5, "c")], Pairs(OnDisk("New")));
        Assert.Equal([(1, "s")], Pairs(OnDisk("Moved")));
    }

    [Fact]
    public void ALink_TouchesOnlyItsConnector()
    {
        var session = Opened();
        session.SetFamily(TwoPipes(), false);
        session.Link(1, "r");
        session.EditPort(1, session.Glyph.Ports[1] with { Name = "return" });
        SaveLinks(LinkedTo("Acme", (1, "s"), (2, "port 1")));
        session.Save(WritePng);
        Assert.Equal([(1, "s"), (2, "return")], Pairs(OnDisk("Acme")));
        Assert.Equal(["s", "return"], session.LinkedPorts);
    }

    [Fact]
    public void ClearedLinks_AreThoseTheUserSaw()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")));
        session.SetFamily(TwoPipes(), false);
        session.ClearLinks();
        SaveLinks(LinkedTo("Acme", (1, "s"), (2, "r")));
        session.Save(WritePng);
        Assert.Equal([(2, "r")], Pairs(OnDisk("Acme")));
    }

    [Fact]
    public void AFamilySomeoneGaveAnotherSymbol_ComesBackWithWhatTheUserSaw()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")));
        session.SetFamily(TwoPipes(), false);
        session.Link(1, "r");
        SaveLinks(new FamilyLink("Acme", "Else") { Connectors = [new(1, "x")] });
        session.Save(WritePng);
        Assert.Equal("Unit", OnDisk("Acme").Symbol);
        Assert.Equal([(1, "s"), (2, "r")], Pairs(OnDisk("Acme")));
    }

    [Fact]
    public void ARenameThatConcernsNoLink_WritesNoLinkFile()
    {
        var session = Opened();
        session.EditPort(0, session.Glyph.Ports[0] with { Name = "c" });
        session.Save(WritePng);
        Assert.Equal(["Unit.json"], Files());
    }

    [Fact]
    public void DroppedLinkChanges_AreForgotten_ButRenamesStillFollow()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")));
        session.SetFamily(TwoPipes(), false);
        session.Link(1, "r");
        session.DropLinkChanges();
        Assert.Equal(["s", null], session.LinkedPorts);
        Assert.Equal((false, false, false), (session.IsDirty, session.CanUndo, session.CanRedo));

        session.Link(1, "r");
        session.EditPort(0, session.Glyph.Ports[0] with { Name = "c" });
        session.Link(0, null);
        session.SetFamily(TwoPipes(), true);
        session.Link(1, "port 1"); // Another scope, which stays.
        session.SetFamily(TwoPipes(), false);
        session.Undo();
        session.DropLinkChanges();
        Assert.Equal(["c", null], session.LinkedPorts);
        session.Redo();
        Assert.Equal(["c", null], session.LinkedPorts);
        session.Save(WritePng);
        Assert.Equal([(1, "c")], Pairs(OnDisk("Acme")));
        Assert.Contains((2, "port 1"), Pairs(OnDisk("Acme", "Big")));

        session.SetFamily(null, false);
        session.DropLinkChanges();
    }

    [Fact]
    public void Problem_LooksAtTheDiskOncePerChange_AndSaveLooksAgain()
    {
        var session = Session();
        session.Name = "Mine";
        Assert.Null(session.Problem);
        File.WriteAllText(PathOf("Mine.json"), "theirs");
        Assert.Null(session.Problem);
        Assert.Throws<FormatException>(() => session.Save(WritePng));
        Assert.Equal("theirs", File.ReadAllText(PathOf("Mine.json")));
        Assert.Contains("already a symbol", session.Problem);
        session.Name = "Mine 2";
        Assert.Null(session.Problem);
    }

    // ------------------------------------------------------------ the symbol of a family

    [Fact]
    public void AFamily_CanGetTheSymbolWithoutLinks()
    {
        var session = Opened();
        session.AssignFamily(); // No family is picked.
        Assert.False(session.IsAssigned);
        session.SetFamily(TwoPipes(), false);
        Assert.False(session.IsAssigned);
        session.AssignFamily();
        Assert.Equal((true, true, null), (session.IsAssigned, session.IsDirty, session.Notice));
        session.AssignFamily();
        session.Undo();
        Assert.Equal((false, false), (session.IsAssigned, session.CanUndo));
        session.Redo();
        session.EditPort(0, session.Glyph.Ports[0] with { Name = "supply" });
        session.Save(WritePng);
        Assert.Equal(("Unit", 0), (OnDisk("Acme").Symbol, OnDisk("Acme").Connectors.Count));
        Assert.True(session.IsAssigned);
        session.AssignFamily();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Assigning_KeepsLinks_FollowsTheName_AndTellsWhomItTakesTheFamilyFrom()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")), new FamilyLink("Second", "Pump") { Connectors = [new(1, "in")] });
        session.SetFamily(TwoPipes(), false);
        Assert.True(session.IsAssigned);
        session.Name = "Variant";
        Assert.False(session.IsAssigned); // It has the old symbol.
        session.AssignFamily();
        Assert.True(session.IsAssigned);
        Assert.Contains("Acme this symbol in place of Unit", session.Notice);
        session.Name = "Variant 2";
        Assert.True(session.IsAssigned);
        session.SetFamily(TwoPipes() with { Name = "Second" }, true);
        Assert.False(session.IsAssigned);
        session.AssignFamily();
        Assert.Contains("Second, type Big this symbol in place of Pump", session.Notice);
        session.Save(WritePng);
        Assert.Equal(("Variant 2", "Pump", "Variant 2"), (OnDisk("Acme").Symbol, OnDisk("Second").Symbol, OnDisk("Second", "Big").Symbol));
        Assert.Equal([(1, "s")], Pairs(OnDisk("Acme")));
        Assert.Empty(OnDisk("Second", "Big").Connectors);
    }

    [Fact]
    public void ATypeWhoseFamilyHasTheSymbol_HasItToo()
    {
        var session = Opened(LinkedTo("Acme", (1, "s")));
        session.SetFamily(TwoPipes(), true);
        Assert.True(session.IsAssigned);
        session.AssignFamily();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void DroppedLinkChanges_TakeTheAssignmentAlong()
    {
        var session = Opened(new FamilyLink("Acme", "Pump"));
        session.SetFamily(TwoPipes(), false);
        session.AssignFamily();
        session.DropLinkChanges();
        Assert.Equal((false, false, false, null), (session.IsAssigned, session.IsDirty, session.CanUndo, session.Notice));
    }

    [Fact]
    public void ARemovedAssignment_CanBePutBack_ButReplacesNoOther()
    {
        SaveLinks(LinkedTo("Acme", (1, "s")), LinkedTo("Second"));
        var removed = SymbolSession.RemoveAssignment(_folder, "acme", null);
        Assert.NotNull(removed);
        SymbolSession.RestoreAssignment(_folder, removed);
        var links = FamilyLinks.Load(_folder);
        Assert.Equal(["Acme", "Second"], links.Families.Select(l => l.Family).Order());
        Assert.Equal([1], links.Find("Acme", null)!.Connectors.Select(c => c.Id));

        Assert.Contains("by now", Assert.Throws<FormatException>(() => SymbolSession.RestoreAssignment(_folder, removed)).Message);
        Assert.Null(SymbolSession.RemoveAssignment(_folder, "Nobody", null));
    }

    [Fact]
    public void RemovingATypesAssignment_LeavesTheFamilysSymbol_UntilItIsPutBack()
    {
        SaveLinks(LinkedTo("Acme"), new FamilyLink("Acme", "Pump", "Big"));
        var removed = SymbolSession.RemoveAssignment(_folder, "Acme", "Big")!;
        Assert.Equal(("Pump", "Big"), (removed.Symbol, removed.Type));
        Assert.Equal("Unit", FamilyLinks.Load(_folder).Find("Acme", "Big")!.Symbol);

        // What tells the window that the family's symbol has work that putting the link back would drop.
        var session = Opened();
        Assert.Equal((false, false, false), (session.CanUndo, session.CanRedo, session.IsDirty));
        session.AddLine(new(0, 0), new(5, 0));
        Assert.True(session.CanUndo);
        session.Undo();
        Assert.Equal((false, true), (session.CanUndo, session.CanRedo));

        SymbolSession.RestoreAssignment(_folder, removed);
        var links = FamilyLinks.Load(_folder);
        Assert.Equal(("Pump", "Unit"), (links.Find("Acme", "Big")!.Symbol, links.Find("Acme", "Small")!.Symbol));
    }

    [Fact]
    public void AnAssignment_CanBeRemoved()
    {
        SymbolSession.RemoveAssignment(_folder, "Acme", null);
        Assert.Empty(Files());
        SaveLinks(LinkedTo("Acme", (1, "s")), new FamilyLink("Acme", "Pump", "Big"), LinkedTo("Second"));
        SymbolSession.RemoveAssignment(_folder, "acme", null);
        Assert.Equal([("Acme", "Big"), ("Second", null)], FamilyLinks.Load(_folder).Families.Select(l => (l.Family, l.Type)));
        SymbolSession.RemoveAssignment(_folder, "Acme", "Big");
        var left = File.ReadAllText(PathOf(FamilyLinks.FileName));
        SymbolSession.RemoveAssignment(_folder, "Acme", "Small");
        Assert.Equal(left, File.ReadAllText(PathOf(FamilyLinks.FileName)));
        Assert.Equal([FamilyLinks.FileName], Files());

        foreach (var broken in new[] { "{ broken", """{ "families": [ { "family": "Acme", "symbol": "Unit" }, { "family": "B" } ] }""" })
        {
            File.WriteAllText(PathOf(FamilyLinks.FileName), broken);
            Assert.Contains(FamilyLinks.FileName, Assert.Throws<FormatException>(() => SymbolSession.RemoveAssignment(_folder, "Acme", null)).Message);
            Assert.Equal(broken, File.ReadAllText(PathOf(FamilyLinks.FileName)));
        }
    }

    [Theory]
    [InlineData("""{ "family": "A", "symbol": "Unit", "\ud800": 1 }""")]
    [InlineData("""{ "family": "\ud800", "symbol": "Unit" }""")]
    [InlineData("""{ "family": "A", "symbol": "Unit", "connectors": [ { "id": 1, "port": "s", "\udc00x": 1 } ] }""")]
    [InlineData("""{ "family": "A", "symbol": "Unit", "connectors": [ { "id": 1, "port": "\ud800" } ] }""")]
    public void HalfACharacterInTheLinks_IsAMistakeOfThatEntryOnly(string entry)
    {
        File.WriteAllText(PathOf(FamilyLinks.FileName), $$"""{ "families": [ {{entry}}, { "family": "Good", "symbol": "Pump" } ] }""");
        var links = FamilyLinks.Load(_folder, out var skipped);
        Assert.Single(skipped);
        Assert.Equal("Pump", links.Find("Good", null)!.Symbol);
        Assert.Single(SymbolCatalog.Load(_folder).Problems, p => !p.Contains("does not exist"));
    }

    // ------------------------------------------------------------ folders that cannot replace files

    [Theory]
    [InlineData(typeof(IOException), false)]
    [InlineData(typeof(UnauthorizedAccessException), false)]
    [InlineData(typeof(PlatformNotSupportedException), false)]
    [InlineData(typeof(IOException), true)] // Failed halfway, after the old file was moved away.
    public void WhereReplacingFails_FilesAreMoved_AndStillPutBack(Type error, bool halfway)
    {
        void Fail(string temporary, string target, string backup)
        {
            if (halfway) File.Move(target, backup);
            throw (Exception)Activator.CreateInstance(error)!;
        }

        File.WriteAllText(PathOf("a.json"), "old");
        var files = new FileSet(_folder, Fail);
        files.Add("a.json", path => File.WriteAllText(path, "new"));
        files.Commit();
        files.CleanUp();
        Assert.Equal((1, "new"), (Files().Length, File.ReadAllText(PathOf("a.json"))));

        files = new FileSet(_folder, Fail);
        files.Add("a.json", path => File.WriteAllText(path, "newer"));
        files.Add("b.json", path => File.WriteAllText(path, "b"));
        Directory.CreateDirectory(PathOf("b.json")); // In the way of the second file.
        Assert.ThrowsAny<Exception>(files.Commit);
        files.CleanUp();
        Assert.Equal((1, "new"), (Files().Length, File.ReadAllText(PathOf("a.json"))));
    }

    [Fact]
    public void ABackupName_IsNoLongerThanTheOthers()
    {
        // A path has a limit, so a file that could be saved once must not need a longer one the next time.
        var name = new string('a', 100) + ".json";
        File.WriteAllText(PathOf(name), "one");
        var files = new FileSet(_folder, (temporary, target, backup) =>
        {
            Assert.InRange(backup.Length, 1, temporary.Length);
            File.Replace(temporary, target, backup);
        });
        files.Add(name, path => File.WriteAllText(path, "two"));
        files.Commit();
        files.CleanUp();
        Assert.Equal((1, "two"), (Files().Length, File.ReadAllText(PathOf(name))));
    }

    [Fact]
    public void AFileThatCannotBePutBack_IsNamedAndKept()
    {
        File.WriteAllText(PathOf("a.json"), "old");
        var files = new FileSet(_folder, (_, target, backup) =>
        {
            // In the way of putting it back, as a folder can be neither replaced nor deleted as a file.
            File.Move(target, backup);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "x"), "");
            throw new IOException("broken");
        });
        files.Add("a.json", path => File.WriteAllText(path, "new"));
        var error = Assert.Throws<IOException>(files.Commit);
        files.CleanUp();
        var backup = Assert.Single(Files());
        Assert.StartsWith("~a.json.", backup);
        Assert.Contains(backup, error.Message);
        Assert.Equal("old", File.ReadAllText(PathOf(backup)));
    }

    [Fact]
    public void AProtectedFile_IsNotReplacedByMovingIt()
    {
        File.WriteAllText(PathOf("a.json"), "old");
        File.SetAttributes(PathOf("a.json"), FileAttributes.ReadOnly);
        var files = new FileSet(_folder, (_, _, _) => throw new UnauthorizedAccessException());
        files.Add("a.json", path => File.WriteAllText(path, "new"));
        Assert.Throws<UnauthorizedAccessException>(files.Commit);
        files.CleanUp();
        File.SetAttributes(PathOf("a.json"), FileAttributes.Normal);
        Assert.Equal((1, "old"), (Files().Length, File.ReadAllText(PathOf("a.json"))));
    }
}
