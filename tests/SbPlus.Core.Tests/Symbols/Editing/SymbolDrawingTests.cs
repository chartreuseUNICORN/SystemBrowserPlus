using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

/// <summary>Reading a symbol into shapes, changing them and writing them back.</summary>
public sealed class SymbolDrawingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sbplus-drawing").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly Action<PixelImage, string> WritePng = (p, path) => File.WriteAllText(path, $"png {p.Width}x{p.Height}");

    private string PathOf(string file) => Path.Combine(_folder, file);

    private SymbolSession Session() => new(_folder, SymbolCatalog.Load(_folder));

    private SymbolSession Opened(string paths, string more = "", double width = 60, double height = 40)
    {
        File.WriteAllText(PathOf("Unit.json"), $$"""{ "width": {{width}}, "height": {{height}}, "paths": [ {{paths}} ] {{more}} }""");
        var session = Session();
        session.Open("Unit");
        return session;
    }

    /// <summary>A session without a line in it.</summary>
    private SymbolSession Empty()
    {
        var session = Session();
        session.NewBlank();
        session.Delete(session.Shapes.Select(s => s.Id).ToList());
        return session;
    }

    private static SketchPoint P(double x, double y) => new(x, y);

    private static SketchLine Line(SymbolSession session, int id) => (SketchLine)session.Shapes.Single(s => s.Id == id);

    private static List<int> Ids(SymbolSession session) => session.Shapes.Select(s => s.Id).ToList();

    private SymbolGlyph Reopened(SymbolSession session)
    {
        session.Save(WritePng);
        return SymbolFile.Parse(File.ReadAllText(PathOf(session.Name + ".json")), _folder);
    }

    private static IEnumerable<(string Name, SymbolGlyph Glyph)> BuiltIn() =>
        SymbolCatalog.BuiltIn.Names.Where(n => SymbolCatalog.BuiltIn.Get(n) is not null).Select(n => (n, SymbolCatalog.BuiltIn.Get(n)!));

    // ------------------------------------------------------------ reading and writing

    [Fact]
    public void EveryBuiltIn_IsReadIntoShapesThatLookTheSame_AndStaysAsWrittenWhenUntouched()
    {
        var session = Session();
        foreach (var (name, glyph) in BuiltIn())
        {
            session.Open(name);
            Assert.Equal(glyph.Paths, session.Glyph.Paths);
            Assert.NotEmpty(session.Shapes);
            Assert.Equal(session.Shapes.Count, Ids(session).Distinct().Count());
            Assert.Equal(default, session.Origin);
            Assert.All(session.Shapes, s => Assert.Equal(s is SketchText, s.Data.Length == 0));

            // Every line touched and put back, so that every path is written anew.
            foreach (var part in new[] { 1, 0 })
            {
                var ids = Ids(session);
                session.Move(ids, 7, 3);
                session.Move(ids, -7, -3);
                PaintedSymbol.AssertSame(glyph, session.Glyph, session.Origin, name);
                Assert.Equal(ids, Ids(session));
                session.Delete([part == 1 ? -1 : -2]); // Nothing there.
            }
        }
    }

    [Fact]
    public void EveryBuiltIn_SavedAfterAChange_ReadsBackTheSame()
    {
        foreach (var (name, glyph) in BuiltIn())
        {
            var session = Session();
            session.Open(name);
            var ids = Ids(session);
            session.Move(ids, 5, 0);
            session.Move(ids, -5, 0);
            var saved = Reopened(session);
            PaintedSymbol.AssertSame(glyph, saved, session.Origin, name);

            // A second time nothing changes at all.
            var kinds = session.Shapes.Select(s => s.GetType()).ToList();
            session.Open(session.Name);
            Assert.Equal(kinds, session.Shapes.Select(s => s.GetType()));
            var again = Ids(session);
            session.Move(again, 5, 0);
            session.Move(again, -5, 0);
            Assert.Equal(saved.Paths.Select(p => (p.Fill, p.Data)), session.Glyph.Paths.Select(p => (p.Fill, p.Data)));
        }
    }

    [Fact]
    public void EveryBuiltIn_KeepsItsLooks_WhenItsLinesAreMovedOneAtATimeAndBack()
    {
        var session = Session();
        foreach (var (name, glyph) in BuiltIn())
        {
            session.Open(name);
            foreach (var shape in session.Shapes)
            {
                // Within a drag nothing is lost, even what a step in between would lose.
                session.BeginDrag();
                session.Move([shape.Id], 1.3, 0.7);
                session.Move([shape.Id], 0, 0);
                session.EndDrag(true);
            }

            Assert.False(session.CanUndo);
            Assert.Equal(glyph.Paths, session.Glyph.Paths);
        }
    }

    [Fact]
    public void ACircle_IsOneShape_HoweverItIsWritten()
    {
        var session = Opened("""
            { "data": "M -10 0 A 10 10 0 1 1 10 0 A 10 10 0 1 1 -10 0 Z", "fill": "Body" },
            { "data": "M 0 5 A 5 5 0 0 0 5 0 A 5 5 0 0 0 0 -5 A 5 5 0 0 0 -5 0 A 5 5 0 0 0 0 5" },
            { "data": "M 20 0 A 5 5 0 0 1 25 5 A 9 5 0 0 1 20 0 Z" }
            """);
        Assert.Equal([new SketchCircle(1, P(0, 0), 10), new SketchCircle(2, P(0, 0), 5)], session.Shapes.Take(2));
        Assert.IsType<SketchArc>(session.Shapes[2]);
        Assert.Equal("M -10 0 A 10 10 0 1 1 10 0 A 10 10 0 1 1 -10 0 Z", session.Shapes[0].Data);

        var circle = session.AddCircle(P(3.123456, 4), 2.5);
        var saved = Reopened(session);
        var origin = session.Origin;
        session.Open("Unit");
        var read = Assert.Single(session.Shapes.OfType<SketchCircle>(), c => Math.Abs(c.Radius - 2.5) < 1e-3);
        Assert.Equal(3.123456, read.Center.X + origin.X, tolerance: 1e-3);
        Assert.Equal(4, saved.Paths.Count);
        Assert.True(circle > 2);
    }

    [Fact]
    public void AnUntouchedPath_KeepsItsText()
    {
        const string odd = "M -10 -5 L 0 -5 L 0 -5 L 10 -5";
        var session = Opened($$"""{ "data": "{{odd}}" }, { "data": "M -30 -20 L 30 -20 L 30 20 L -30 20 Z" }""");
        session.AddLine(P(-5, 0), P(5, 0));
        Assert.Equal(odd, Reopened(session).Paths[0].Data);
        Assert.Equal(["M -5 0 L 5 0"], session.Glyph.Paths.Skip(2).Select(p => p.Data));

        // Moved along with the centre of the symbol, still with every step.
        session.AddLine(P(30, 20), P(50, 20));
        Assert.Equal(P(10, 0), session.Origin);
        Assert.Equal("M -20 -5 L -10 -5 L -10 -5 L 0 -5", session.Glyph.Paths[0].Data);
    }

    [Fact]
    public void LinesDrawnOneByOne_AreWrittenAsOneStroke()
    {
        var session = Empty();
        session.AddLine(P(0, 0), P(30, 0));
        session.AddLine(P(30, 20), P(30, 0));
        session.AddArc(P(30, 20), P(0, 20), P(15, 30));
        session.AddLine(P(0, 0), P(0, 20));
        var path = Assert.Single(session.Glyph.Paths);
        Assert.Equal(1, path.Data.Count(c => c == 'M'));
        Assert.EndsWith("Z", path.Data);
        Assert.Equal((30, 30, P(15, 15)), (session.Glyph.Width, session.Glyph.Height, session.Origin));
    }

    [Fact]
    public void OffsetsOfPaths_AreReadAndLost_WithoutMovingAnything()
    {
        // Assembled symbols, such as boards, have paths with an offset.
        var glyph = new SymbolGlyph
        {
            Width = 40, Height = 40, Paths = [new("M 0 0 L 10 0", GlyphFill.None, 5, -5), new("M -5 0 A 5 5 0 1 1 5 0 A 5 5 0 1 1 -5 0 Z", GlyphFill.Solid, -10, 2)],
        };
        var drawing = SketchDrawing.Read(glyph);
        Assert.Equal([new SketchLine(1, P(5, -5), P(15, -5)), new SketchCircle(2, P(-10, 2), 5)], drawing.Shapes);
        Assert.Equal(glyph.Paths, drawing.Paths());
        PaintedSymbol.AssertSame(glyph, glyph with { Paths = drawing.WithOrigin(P(3, 4)).Paths() }, P(3, 4));
    }

    // ------------------------------------------------------------ the box, connection points and other fields

    [Fact]
    public void TheBox_FollowsTheDrawing_AndPointsStayWhereTheyAre()
    {
        var session = Opened("""{ "data": "M -20 -10 L 20 -10 L 20 10 L -20 10 Z", "fill": "Body" }""", """
            , "usesLineColor": true, "hideLabel": true, "rotate": false, "outlineColor": "#102030",
            "ports": [ { "name": "a", "side": "Left", "x": -20, "y": 5, "wide": true, "system": "S" }, { "name": "b", "side": "Bottom", "x": 0, "y": 15, "flow": "Out" } ],
            "texts": [ { "text": "{Mark}", "y": 3, "size": 7 } ], "anchors": { "bus": [ 5, -10 ] }, "outline": "M -20 -10 L 20 -10 L 0 10 Z"
            """);
        session.AddLine(P(20, 0), P(60, 0));
        var glyph = session.Glyph;
        // From the line at the top down to the point below the drawing.
        Assert.Equal((80, 25, P(20, 2.5)), (glyph.Width, glyph.Height, session.Origin));
        Assert.Equal([new GlyphPort(-40, 2.5, Side.Left, PortFlow.Any, "a", true, "S"), new GlyphPort(-20, 12.5, Side.Bottom, PortFlow.Out, "b")], glyph.Ports);
        Assert.Equal((-15, -12.5), glyph.Anchors["bus"]);
        Assert.Equal("M -40 -12.5 L 0 -12.5 L -20 7.5 Z", glyph.Outline);
        Assert.Equal(new GlyphText("{Mark}", -20, 0.5, 7), glyph.Texts.Single());
        Assert.Equal((true, true, false, "#102030"), (glyph.IsLine, glyph.HideDefaultLabel, glyph.CanRotate, glyph.OutlineColor));

        var saved = Reopened(session);
        Assert.Equal(glyph.Ports, saved.Ports);
    }

    [Fact]
    public void Resizing_ScalesTheShapes_AndStretchesCirclesOnlyWhenItMust()
    {
        var session = Opened("""{ "data": "M -10 0 A 10 10 0 1 1 10 0 A 10 10 0 1 1 -10 0 Z", "fill": "Body" }, { "data": "M -30 -20 L 30 20" }""");
        session.Resize(120, 80, false);
        Assert.Equal(new SketchCircle(1, P(0, 0), 20), session.Shapes[0]);
        session.Resize(120, 40, false);
        Assert.Equal(1, session.Shapes[0].Id);
        Assert.Equal([typeof(SketchArc), typeof(SketchArc), typeof(SketchLine)], session.Shapes.Select(s => s.GetType()));
        Assert.Equal(GlyphFill.Body, session.FillAt(0, 0));
        Assert.Equal((120, 40), (session.Glyph.Width, session.Glyph.Height));
        var before = session.Glyph;
        session.Move(Ids(session), 1, 0);
        session.Move(Ids(session), -1, 0);
        PaintedSymbol.AssertSame(before, session.Glyph, session.Origin);
        for (var i = 0; i < 4; i++) session.Undo();
        Assert.Equal(new SketchCircle(1, P(0, 0), 10), session.Shapes[0]);
    }

    [Fact]
    public void AfterDeletingEverything_TheSymbolStaysUsable()
    {
        var session = Session();
        session.NewBlank();
        session.AddPort(-45, 0, Side.Left);
        session.Delete(Ids(session));
        Assert.Empty(session.Glyph.Paths);
        Assert.True(session.Glyph.Width >= 1 && session.Glyph.Height >= 1);
        Assert.Contains("Nothing is drawn", session.Problem);
        Assert.Throws<FormatException>(() => session.Save(WritePng));
        Assert.Empty(session.Dimensions([]));
        session.Resize(10, 10, true);

        // Texts alone make a symbol.
        session.AddText(P(-45, 0), "{Mark}", 10);
        Assert.Null(session.Problem);
        Assert.Equal("{Mark}", Reopened(session).Texts.Single().Format);
        session.Undo();
        session.AddLine(P(0, 0), P(0, 30));
        Assert.Null(session.Problem);
    }

    [Fact]
    public void LinesCanBeDrawnOverAPicture()
    {
        var session = Session();
        var picture = PictureImportTests.Picture(200, 100, (x, y) => x >= 50 && x < 150 && y >= 25 && y < 75 ? 0xFF000000 : 0xFFFFFFFF);
        session.NewFromPicture("Photo", picture, false);
        Assert.Null(session.Problem);
        var before = session.Glyph.Outline!;
        session.AddLine(P(45, 0), P(65, 0));
        Assert.Equal((110, 45, -10, 90), (session.Glyph.Width, session.Glyph.Height, session.Glyph.Images[0].X, session.Glyph.Images[0].Width));
        Assert.Equal(PathScale.Apply(before, 1, 1, -10), session.Glyph.Outline);
        session.SetPictureOptions(session.PictureOptions! with { Recolor = !session.PictureOptions.Recolor });
        Assert.Equal(PathScale.Apply(before, 1, 1, -10), session.Glyph.Outline);
        session.Save(WritePng);
        session.ReplacePicture(picture, false);
        Assert.Empty(session.Shapes);
        Assert.Empty(session.Glyph.Paths);

        // With a picture, width and height go together.
        session.SetDimension(session.Dimensions([]).Single(d => d.Kind == DimensionKind.Width), 60);
        Assert.Equal((60, 60, 30), (session.Glyph.Width, session.Glyph.Images[0].Width, session.Glyph.Images[0].Height));
    }

    // ------------------------------------------------------------ drawing, undo and dragging

    [Fact]
    public void ShapesThatCannotBeSeen_AreRefused()
    {
        var session = Session();
        session.NewBlank();
        var look = session.Glyph;
        Assert.Throws<FormatException>(() => session.AddLine(P(1, 1), P(1, 1)));
        Assert.Throws<FormatException>(() => session.AddLine(P(0, 0), P(5000, 0)));
        Assert.Throws<FormatException>(() => session.AddLine(P(0, 0), P(double.NaN, 0)));
        Assert.Throws<FormatException>(() => session.AddArc(P(0, 0), P(10, 0), P(5, 0)));
        Assert.Throws<FormatException>(() => session.AddCircle(P(0, 0), 0));
        Assert.Throws<FormatException>(() => session.AddCircle(P(0, 0), double.PositiveInfinity));
        Assert.Throws<FormatException>(() => session.AddText(P(0, 0), " ", 10));
        Assert.Throws<FormatException>(() => session.AddText(P(0, 0), "a", 0));
        Assert.Throws<FormatException>(() => session.AddText(P(double.NaN, 0), "a", 5));
        Assert.Same(look, session.Glyph);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Texts_CanBeAddedChangedMovedAndDeleted()
    {
        var session = Session();
        session.NewBlank();
        var id = session.AddText(P(1, 2), "{Mark}", 9);
        Assert.Equal(new SketchText(id, P(1, 2), "{Mark}", 9), session.Shapes[session.Shapes.Count - 1]);
        Assert.Equal((90, 60), (session.Glyph.Width, session.Glyph.Height));
        session.EditText(id, "TI", 12);
        session.Move([id], 3, 3);
        Assert.Equal(new GlyphText("TI", 4, 5, 12), session.Glyph.Texts.Single());
        session.EditText(id, "TI", 12);
        for (var i = 0; i < 3; i++) session.Undo();
        Assert.Empty(session.Glyph.Texts);
        session.Redo();
        session.Delete([id]);
        Assert.Empty(session.Glyph.Texts);
        Assert.Throws<ArgumentException>(() => session.EditText(id, "x", 5));
        Assert.Throws<FormatException>(() => session.EditText(1, "", 5));
    }

    [Fact]
    public void Undo_BringsShapesBackWithTheirIds()
    {
        var session = Session();
        session.NewBlank();
        var steps = new List<Action>
        {
            () => session.AddLine(P(0, -30), P(0, 30)), () => session.Fill(-10, 0, GlyphFill.Solid), () => session.AddCircle(P(60, 0), 8),
            () => session.Move([1], 0, -5), () => session.AddArc(P(0, 0), P(10, 0), P(5, 5)), () => session.Resize(200, 70, false),
            () => session.Align(AlignKind.Parallel, [1, 5]), () => session.Delete([2, 5]), () => session.AddLine(P(0, 0), P(9, 9)),
            () => session.SetDimension(session.Dimensions([])[0], 50),
        };
        string Look() => $"{session.Origin} {string.Join(";", session.Shapes)} {SymbolFile.Write(session.Glyph)}";
        var looks = new List<string> { Look() };
        foreach (var step in steps)
        {
            step();
            looks.Add(Look());
        }

        Assert.Equal(looks.Count, looks.Distinct().Count());
        foreach (var look in looks.AsEnumerable().Reverse().Skip(1))
        {
            session.Undo();
            Assert.Equal(look, Look());
        }

        Assert.False(session.CanUndo);
        foreach (var look in looks.Skip(1))
        {
            session.Redo();
            Assert.Equal(look, Look());
        }
    }

    [Fact]
    public void ADrag_IsOneStep_DoneToTheDrawingAsItWas()
    {
        var session = Session();
        session.NewBlank();
        var events = 0;
        session.Changed += () => events++;
        session.BeginDrag();
        for (var i = 1; i <= 5; i++) session.Move([1], 0, -i);
        Assert.Equal((5, false), (events, session.CanUndo));
        Assert.Equal(-35, Line(session, 1).Start.Y);
        Assert.Equal((65, P(0, -2.5)), (session.Glyph.Height, session.Origin));
        session.EndDrag(true);
        Assert.Equal((6, true), (events, session.CanUndo));
        session.Undo();
        Assert.Equal((-30, false), (Line(session, 1).Start.Y, session.CanUndo));
        session.Redo();

        session.BeginDrag();
        var a = session.AddLine(P(0, 0), P(5, 5));
        Assert.Equal(a, session.AddLine(P(0, 0), P(9, 9)));
        Assert.Equal(P(9, 9), Line(session, a).End);
        Assert.Throws<FormatException>(() => session.AddLine(P(0, 0), P(0, 0)));
        Assert.Equal(P(9, 9), Line(session, a).End);
        session.EndDrag(false);
        Assert.DoesNotContain(session.Shapes, s => s.Id == a);

        // Undo in the middle only puts the drag back.
        session.BeginDrag();
        session.Move([1], 0, -50);
        session.Undo();
        Assert.Equal((-35, true), (Line(session, 1).Start.Y, session.CanUndo));
        session.EndDrag(true);
        session.BeginDrag();
        session.EndDrag(true);
        session.Undo();
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void ADrag_DoesNotLookAtTheDisk()
    {
        var session = Session();
        session.NewBlank();
        session.Name = "Mine";
        Assert.Null(session.Problem);
        session.BeginDrag();
        session.Move([1], 1, 1);
        File.WriteAllText(PathOf("Mine.json"), "theirs");
        Assert.Null(session.Problem);
        session.Move([1], 2, 1);
        Assert.Null(session.Problem);
        session.EndDrag(true);
        Assert.Contains("already a symbol", session.Problem);
        session.Name = "Mine 2";
        session.BeginDrag();
        session.Delete(Ids(session));
        Assert.Contains("Nothing is drawn", session.Problem);
        session.EndDrag(false);
        Assert.Null(session.Problem);
    }

    [Fact]
    public void ADragThatIsStillGoing_IsKeptBySavingAndByTheNextDrag()
    {
        var session = Session();
        session.NewBlank();
        session.BeginDrag();
        session.Move([1], 0, -5);
        session.BeginDrag();
        session.Move([1], 0, -5);
        session.Save(WritePng);
        Assert.Equal((70, false, false), (session.Glyph.Height, session.IsDirty, session.CanUndo));
        session.EndDrag(false);
        Assert.Equal(70, session.Glyph.Height);
    }

    // ------------------------------------------------------------ moving

    [Fact]
    public void MovingAnEdge_TakesTheCornersAlong_AndTheFill()
    {
        var session = Session();
        session.NewBlank(); // 1 top, 2 right, 3 bottom, 4 left
        session.Move([1], 5, -10);
        Assert.Equal((P(-40, -40), P(50, -40)), (Line(session, 1).Start, Line(session, 1).End));
        Assert.Equal((P(50, -40), P(45, 30)), (Line(session, 2).Start, Line(session, 2).End));
        Assert.Equal(P(-40, -40), Line(session, 4).End);
        Assert.Equal(GlyphFill.Body, session.FillAt(0, -35));
        Assert.Equal((95, 70), (session.Glyph.Width, session.Glyph.Height));
        Assert.EndsWith("Z", Assert.Single(session.Glyph.Paths).Data);
    }

    [Fact]
    public void AnArcThatMeetsAMovedLine_KeepsItsShape()
    {
        var session = Empty();
        var line = session.AddLine(P(0, 0), P(10, 0));
        var arc = session.AddArc(P(10, 0), P(10, 20), P(20, 10));
        session.MoveGrip(session.Grips([line]).Single(g => g.Kind == GripKind.End), 10, -20);
        var moved = (SketchArc)session.Shapes.Single(s => s.Id == arc);
        Assert.Equal((P(10, -20), P(10, 20), 20, true), (moved.Start, moved.End, moved.RadiusX, moved.IsClockwise));
        session.Move([line, arc], 3, 3);
        Assert.Equal(20, ((SketchArc)session.Shapes.Single(s => s.Id == arc)).RadiusX);
    }

    [Fact]
    public void Grips_AreWhereTheyLook_AndMoveWhatTheySay()
    {
        var session = Session();
        session.NewBlank();
        Assert.Equal([(GripKind.Start, P(-45, -30)), (GripKind.End, P(45, -30)), (GripKind.Middle, P(0, -30))], session.Grips([1]).Select(g => (g.Kind, g.At)));
        session.MoveGrip(session.Grips([1])[1], 60, -40);
        Assert.Equal((P(60, -40), P(60, -40)), (Line(session, 1).End, Line(session, 2).Start));
        session.MoveGrip(session.Grips([3])[2], session.Grips([3])[2].At.X, 50);
        Assert.Equal((50, 50), (Line(session, 3).Start.Y, Line(session, 2).End.Y));

        var circle = session.AddCircle(P(0, 0), 10);
        var grips = session.Grips([circle]);
        Assert.Equal([P(0, 0), P(10, 0), P(0, 10), P(-10, 0), P(0, -10)], grips.Select(g => new SketchPoint(Math.Round(g.At.X, 9) + 0.0, Math.Round(g.At.Y, 9) + 0.0)));
        session.MoveGrip(grips[2], 3, 4);
        session.MoveGrip(grips[0], 1, 1);
        Assert.Equal(new SketchCircle(circle, P(1, 1), 5), session.Shapes.Single(s => s.Id == circle));

        var arc = session.AddArc(P(0, 0), P(20, 0), P(10, -10));
        Assert.Equal(4, session.Grips([arc]).Count);
        var middle = session.Grips([arc]).Single(g => g.Kind == GripKind.Middle);
        Assert.Equal(-10, middle.At.Y, 9);
        session.MoveGrip(middle, 10, 5);
        Assert.Equal(5, session.Grips([arc]).Single(g => g.Kind == GripKind.Middle).At.Y, 9);
        session.MoveGrip(middle, 10, 0); // On the line between the ends it stays an arc.
        Assert.IsType<SketchArc>(session.Shapes.Single(s => s.Id == arc));

        var text = session.AddText(P(0, 0), "a", 5);
        session.MoveGrip(session.Grips([text]).Single(), 7, 8);
        Assert.Equal(P(7, 8), ((SketchText)session.Shapes.Single(s => s.Id == text)).At);
        Assert.Empty(session.Grips([99]));
        session.MoveGrip(new SketchGrip(99, GripKind.Start, 0, default), 1, 1);
    }

    [Fact]
    public void AMoveThatMakesALineVanish_DoesNothing()
    {
        var session = Session();
        session.NewBlank();
        session.MoveGrip(session.Grips([1])[0], 45, -30);
        session.MoveGrip(session.Grips([1])[0], -45, 30); // The left side would be gone.
        session.Move([1], 99999, 0);
        Assert.False(session.CanUndo);
    }

    // ------------------------------------------------------------ picking

    [Fact]
    public void ShapeAt_FindsTheNearest_AndTextsAnywhere()
    {
        var session = Session();
        session.NewBlank();
        var circle = session.AddCircle(P(0, 0), 10);
        var text = session.AddText(P(20, 0), "Text", 10);
        Assert.Equal(1, session.ShapeAt(10, -29, 3));
        Assert.Null(session.ShapeAt(0, 0, 3));
        Assert.Equal(circle, session.ShapeAt(8, 8, 3));
        Assert.Equal(text, session.ShapeAt(24, 3, 3));
        var line = session.AddLine(P(20, -20), P(20, 20));
        Assert.Equal(line, session.ShapeAt(20.2, 0, 3));
        Assert.Equal(text, session.ShapeAt(23, 0, 3));
    }

    [Fact]
    public void ShapesIn_TakesWhatIsInside_OrAlsoWhatIsCrossed()
    {
        var session = Session();
        session.NewBlank();
        var circle = session.AddCircle(P(0, 0), 10);
        var text = session.AddText(P(30, 0), "T", 10);
        Assert.Equal([circle], session.ShapesIn(P(12, 12), P(-12, -12), false));
        Assert.Equal([circle], session.ShapesIn(P(12, 1), P(9, -1), true));
        Assert.Empty(session.ShapesIn(P(2, 2), P(-2, -2), true)); // Inside the circle, touching nothing.
        Assert.Equal([1, 2, circle, text], session.ShapesIn(P(-1, -40), P(60, 5), true));
        Assert.Equal(6, session.ShapesIn(P(-50, -50), P(50, 50), false).Count);
    }

    // ------------------------------------------------------------ fills

    [Fact]
    public void AFill_TakesTheSmallestLoop_AndIsWrittenOnce()
    {
        var session = Empty();
        foreach (var (a, b) in new[] { (P(0, 0), P(40, 0)), (P(40, 0), P(40, 20)), (P(40, 20), P(0, 20)), (P(0, 20), P(0, 0)) }) session.AddLine(a, b);
        Assert.Equal(GlyphFill.None, session.FillAt(10, 10));
        Assert.Null(session.FillAt(50, 10));
        Assert.Throws<FormatException>(() => session.Fill(50, 10, GlyphFill.Body));
        session.Fill(10, 10, GlyphFill.Body);
        Assert.Equal([new GlyphPath("M -20 -10 L 20 -10 L 20 10 L -20 10 Z", GlyphFill.Body)], session.Glyph.Paths);

        // A line across it, and only one half solid.
        var across = session.AddLine(P(10, -5), P(10, 25));
        session.Fill(5, 10, GlyphFill.Solid);
        Assert.Equal((GlyphFill.Solid, GlyphFill.Body), (session.FillAt(5, 10), session.FillAt(30, 10)));
        var before = session.Glyph;
        Assert.Equal(('s', 'b'), (PaintedSymbol.ColorAt(before, -15, 0), PaintedSymbol.ColorAt(before, 10, 0)));

        // Read back, it is still one line that the fill follows.
        var count = session.Shapes.Count;
        session.Save(WritePng);
        session.Open(session.Name);
        Assert.Equal(count, session.Shapes.Count);
        PaintedSymbol.AssertSame(before, session.Glyph);
        var line = session.Shapes.OfType<SketchLine>().Single(l => Math.Abs(l.End.Y - l.Start.Y) > 25).Id;
        session.Move([line], 10, 0);
        Assert.Equal(GlyphFill.Solid, session.FillAt(-20 + 15, 0));
        session.Delete([line]);
        Assert.Equal(GlyphFill.Body, session.FillAt(-15, 0));
        Assert.True(across > 0);
    }

    [Fact]
    public void AFill_HidesNothing()
    {
        var session = Session();
        session.NewBlank();
        session.Fill(0, 0, GlyphFill.None);
        Assert.Equal(GlyphFill.None, session.FillAt(0, 0));
        var circle = session.AddCircle(P(0, 0), 10);
        session.Fill(0, 0, GlyphFill.Solid);
        session.AddLine(P(20, 0), P(30, 0));
        session.Fill(-30, 0, GlyphFill.Body);
        var glyph = session.Glyph;
        Assert.Equal(('b', 's', 's', 'b'), (PaintedSymbol.ColorAt(glyph, -30, 0), PaintedSymbol.ColorAt(glyph, 0, 0), PaintedSymbol.ColorAt(glyph, 25, 0), PaintedSymbol.ColorAt(glyph, 25, 5)));

        // A hole in a fill, which closes again, and goes with the fill around it.
        session.Delete([circle]);
        circle = session.AddCircle(P(0, 0), 10);
        session.Fill(0, 0, GlyphFill.None);
        Assert.Equal((GlyphFill.None, GlyphFill.Body), (session.FillAt(0, 0), session.FillAt(-30, 0)));
        Assert.Equal((' ', 'b'), (PaintedSymbol.ColorAt(session.Glyph, 0, 0), PaintedSymbol.ColorAt(session.Glyph, -30, 0)));
        var saved = Reopened(session);
        PaintedSymbol.AssertSame(session.Glyph, saved);
        session.Fill(0, 0, GlyphFill.Body);
        Assert.Equal('b', PaintedSymbol.ColorAt(session.Glyph, 0, 0));
        session.Undo();
        session.Fill(-30, 0, GlyphFill.Solid);
        Assert.Equal((' ', 's'), (PaintedSymbol.ColorAt(session.Glyph, 0, 0), PaintedSymbol.ColorAt(session.Glyph, -30, 0)));
        session.Delete([1]);
        Assert.Equal((GlyphFill.None, null), (session.FillAt(0, 0), session.FillAt(-30, 0)));
    }

    [Fact]
    public void FillsOfABuiltIn_AreFoundAndFollow()
    {
        var session = Session();
        session.Open("CheckValve");
        Assert.Equal((GlyphFill.Solid, GlyphFill.Body), (session.FillAt(-8, 0), session.FillAt(8, 0)));
        // The bar beside the valve is a line of its own.
        var bar = session.Shapes.OfType<SketchLine>().Single(l => l.Start == P(12, -9)).Id;
        session.Move([bar], 10, 0);
        Assert.Equal((GlyphFill.Solid, GlyphFill.Body), (session.FillAt(-8, 0), session.FillAt(8, 0)));
        // Both fills share the left edge.
        session.Move([1], -10, 0);
        Assert.Equal((GlyphFill.Solid, GlyphFill.Body), (session.FillAt(-18, 0), session.FillAt(8, 0)));
        session.Delete([1]);
        Assert.Null(session.FillAt(-18, 0));

        session.Open("CircuitBreaker");
        session.Fill(-7.5, 0, GlyphFill.None);
        Assert.Equal((GlyphFill.None, GlyphFill.Solid), (session.FillAt(-7.5, 0), session.FillAt(7.5, 0)));
        session.Fill(7.5, 0, GlyphFill.Body);
        Assert.Equal((GlyphFill.None, GlyphFill.Body), (session.FillAt(-7.5, 0), session.FillAt(7.5, 0)));
    }

    [Fact]
    public void AFill_CanLieBetweenArcsCirclesAndTangents()
    {
        var session = Empty();
        session.AddCircle(P(0, 0), 10);
        session.AddCircle(P(12, 0), 10);
        session.Fill(6, 0, GlyphFill.Solid); // The lens they share.
        Assert.Equal((GlyphFill.Solid, GlyphFill.None, GlyphFill.None), (session.FillAt(6, 5), session.FillAt(-5, 0), session.FillAt(17, 0)));
        session.Fill(-5, 0, GlyphFill.Body); // The moon left of it.
        var glyph = session.Glyph;
        double ox = session.Origin.X, oy = session.Origin.Y;
        Assert.Equal(('b', 's', ' '), (PaintedSymbol.ColorAt(glyph, -5 - ox, -oy), PaintedSymbol.ColorAt(glyph, 6 - ox, -oy), PaintedSymbol.ColorAt(glyph, 17 - ox, -oy)));
        PaintedSymbol.AssertSame(glyph, Reopened(session));

        // Lines that run smoothly into arcs.
        session = Empty();
        session.AddLine(P(0, 0), P(30, 0));
        session.AddArc(P(30, 0), P(30, 10), P(35, 5));
        session.AddLine(P(30, 10), P(0, 10));
        session.AddArc(P(0, 10), P(0, 0), P(-5, 5));
        session.Fill(15, 5, GlyphFill.Body);
        Assert.Equal((GlyphFill.Body, GlyphFill.Body, null), (session.FillAt(34, 5), session.FillAt(-4, 5), session.FillAt(36, 5)));
        Assert.Single(session.Glyph.Paths);
        session.Resize(session.Glyph.Width * 2, session.Glyph.Height, false);
        Assert.Equal(GlyphFill.Body, session.FillAt(15, 5));
    }

    [Fact]
    public void ACircleWithAFillAcross_CanBeStretched()
    {
        var session = Empty();
        session.AddCircle(P(0, 0), 10);
        session.AddLine(P(-10, 0), P(10, 0));
        session.AddLine(P(0, -10), P(0, 10));
        session.Fill(3, 3, GlyphFill.Solid);
        session.Fill(-3, -3, GlyphFill.Body);
        session.Resize(40, 20, false);
        Assert.Equal((GlyphFill.Solid, GlyphFill.Body, GlyphFill.None), (session.FillAt(6, 3), session.FillAt(-6, -3), session.FillAt(6, -3)));
        var before = session.Glyph;
        PaintedSymbol.AssertSame(before, Reopened(session));
    }

    [Fact]
    public void APathFilledWithoutBeingClosed_StaysOpen()
    {
        var session = Opened("""{ "data": "M -30 -20 L 30 -20 L 30 20", "fill": "Body" }""");
        Assert.Equal(GlyphFill.Body, session.FillAt(20, -10));
        var before = session.Glyph;
        session.Move([1, 2], 5, 0);
        session.Move([1, 2], -5, 0);
        Assert.DoesNotContain("Z", session.Glyph.Paths.Single().Data);
        PaintedSymbol.AssertSame(before, session.Glyph, session.Origin);
        session.Fill(20, -10, GlyphFill.None);
        Assert.Null(session.FillAt(20, -10));
    }

    private SymbolSession Blank(params (SketchPoint A, SketchPoint B)[] lines)
    {
        var session = Session();
        session.NewBlank();
        foreach (var (a, b) in lines) session.AddLine(a, b);
        return session;
    }

    /// <summary>Saves and opens it, and checks that it has the same shapes and looks the same. Coordinates start at the new centre.</summary>
    private static void Reopen(SymbolSession session, string name = "")
    {
        var before = session.Glyph;
        var count = session.Shapes.Count;
        session.Save(WritePng);
        session.Open(session.Name);
        Assert.True(count == session.Shapes.Count, $"{name}: {count} shapes became {session.Shapes.Count}\n{PaintedSymbol.Data(before)}");
        // Everything written anew, so that what is painted comes from the fills as they were understood.
        session.Move(Ids(session), 4, 0);
        session.Move(Ids(session), -4, 0);
        PaintedSymbol.AssertSame(before, session.Glyph, session.Origin, name);
    }

    [Fact]
    public void LinesThatAFillSharesAPartOf_AreOneLineAfterReopening()
    {
        var session = Blank((P(-45, 0), P(45, 0)), (P(0, -30), P(0, 30)));
        session.Fill(-20, -15, GlyphFill.None);
        Reopen(session);
        var upright = session.Shapes.OfType<SketchLine>().Single(l => l.Start.X == 0 && l.End.X == 0).Id;
        session.Move([upright], 15, 0);
        // The hole ends at the line all the way down.
        Assert.Equal((GlyphFill.None, GlyphFill.None, GlyphFill.Body), (session.FillAt(12, -28), session.FillAt(12, -2), session.FillAt(18, -15)));
        Assert.Equal((' ', ' '), (PaintedSymbol.ColorAt(session.Glyph, 12, -28), PaintedSymbol.ColorAt(session.Glyph, 12, -2)));

        session = Blank((P(-45, -30), P(45, 30)), (P(-45, 30), P(45, -30)));
        session.Fill(0, -20, GlyphFill.None);
        Reopen(session);

        session = Blank();
        session.AddCircle(P(45, 30), 10);
        session.Fill(42, 27, GlyphFill.None);
        Reopen(session);

        session = Blank((P(-10, -30), P(-10, 10)), (P(-10, 0), P(45, 0)));
        session.Fill(-30, 0, GlyphFill.Solid);
        Reopen(session);

        // An arc that goes on inside the fill.
        session = Blank();
        session.AddArc(P(-45, 0), P(20, 0), P(0, -25));
        session.AddLine(P(-20, -30), P(-20, 30));
        session.Fill(30, 0, GlyphFill.Solid);
        Reopen(session);
    }

    [Fact]
    public void ALineInsideAFilledPath_EnclosesNothing_AndStopsLinesWhereItIsDrawn()
    {
        const string box = "M -20 -10 L 20 -10 L 20 10 L -20 10 Z";
        var session = Opened($$"""{ "data": "{{box}} M -28 0 L 28 0", "fill": "Body" }""");
        Assert.Equal(5, session.Shapes.Count);
        var before = session.Glyph;
        Assert.Equal(' ', PaintedSymbol.ColorAt(before, 25, 3));
        Reopen(session);
        SymbolGlyph Of(params GlyphPath[] paths) => new() { Width = 60, Height = 40, Paths = paths };
        var apart = Of(new GlyphPath(box, GlyphFill.Body), new GlyphPath("M -28 0 L 28 0"));
        foreach (var side in new[] { Side.Left, Side.Right, Side.Top, Side.Bottom })
        {
            foreach (var along in new[] { -9.0, 0, 7 })
            {
                var at = side switch { Side.Left => (-30, along), Side.Right => (30, along), Side.Top => (along, -20), _ => (along, 20.0) };
                var place = new Attachment(at.Item1, at.Item2, side);
                Assert.Equal(GlyphOutline.Reach(apart, 0, place), GlyphOutline.Reach(before, 0, place));
            }
        }
    }

    [Fact]
    public void AStretchedCircle_KeepsAFillAcrossIt()
    {
        var session = Empty();
        session.AddCircle(P(0, 0), 10);
        session.AddLine(P(0, -10), P(0, 10));
        session.Fill(-5, 0, GlyphFill.Solid);
        Reopen(session);
        session.Resize(40, 20, false);
        Assert.Equal(3, session.Shapes.Count);
        Reopen(session);
        session.Move(session.Shapes.Where(s => s is SketchArc).Select(s => s.Id).ToList(), 5, 0);
        Assert.Equal((GlyphFill.Solid, null), (session.FillAt(-10, 0), session.FillAt(-18, 0)));
    }

    [Fact]
    public void EmptyingAroundAnEmptyCircle_LeavesItEmpty()
    {
        var session = Blank();
        session.AddCircle(P(-20, 0), 8);
        session.AddLine(P(0, -30), P(0, 30));
        session.Fill(-20, 1, GlyphFill.None);
        session.Fill(-40, 1, GlyphFill.None);
        Assert.Equal((GlyphFill.None, GlyphFill.None, GlyphFill.Body), (session.FillAt(-20, 1), session.FillAt(-40, 1), session.FillAt(20, 1)));
        Assert.Equal((' ', ' ', 'b'), (PaintedSymbol.ColorAt(session.Glyph, -20, 1), PaintedSymbol.ColorAt(session.Glyph, -40, 1), PaintedSymbol.ColorAt(session.Glyph, 20, 1)));
        Reopen(session);
    }

    [Fact]
    public void AHoleThatLeavesItsFill_PaintsNothing()
    {
        char Color(SymbolSession s, double x, double y) => PaintedSymbol.ColorAt(s.Glyph, x - s.Origin.X, y - s.Origin.Y);
        var session = Blank();
        var circle = session.AddCircle(P(0, 0), 8);
        session.Fill(0, 1, GlyphFill.None);
        session.Move([circle], 20, 0);
        Assert.Equal((' ', 'b'), (Color(session, 20, 1), Color(session, 0, 1)));
        session.Move([circle], 25, 0);
        Assert.Equal((' ', 'b'), (Color(session, 50, 1), Color(session, 0, 1)));
        Reopen(session);

        session = Blank();
        circle = session.AddCircle(P(0, 0), 8);
        session.Fill(0, 1, GlyphFill.None);
        session.MoveGrip(session.Grips([circle])[1], 80, 0);
        Assert.Equal((' ', ' ', 'b'), (Color(session, 60, 1), Color(session, 0, 50), Color(session, 0, 1)));
        Reopen(session);
    }

    [Fact]
    public void WhatIsDrawnAndFilledOnce_ReopensWithTheSameShapes()
    {
        var random = new Random(Rounds); // Other drawings when it runs longer.
        for (var round = 0; round < Rounds * 2; round++)
        {
            var session = Blank();
            SketchPoint Any() => P(random.Next(-15, 16) * 3, random.Next(-10, 11) * 3);
            var steps = new List<string>();
            for (var i = random.Next(1, 5); i > 0; i--)
            {
                SketchPoint a = Any(), b = Any(), c = Any();
                var kind = random.Next(6);
                try
                {
                    if (kind == 0) session.AddCircle(a, random.Next(2, 7) * 3);
                    else if (kind == 1) session.AddArc(a, b, c);
                    else if (kind == 2) session.AddLine(P(a.X, -30), P(a.X, 30));
                    else if (kind == 3) session.AddLine(P(-45, a.Y), P(45, a.Y));
                    else session.AddLine(a, b);
                    steps.Add($"{kind} {a} {b} {c}");
                }
                catch (FormatException)
                {
                    // Too short, or no arc.
                }
            }

            // Lines on top of each other may become one.
            var curves = session.Shapes.Select(s => Curve.Of(s)!).ToList();
            if (curves.Any(a => curves.Any(b => !ReferenceEquals(a, b) && a.Covers(b)))) continue;
            var at = P(random.Next(-44, 44) + 0.4, random.Next(-29, 29) + 0.7);
            var fill = (GlyphFill)random.Next(3);
            session.Fill(at.X, at.Y, fill);
            Reopen(session, $"round {round}, {string.Join(", ", steps)}, {fill} at {at}");
        }
    }

    private static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("SBPLUS_ROUNDS"), out var rounds) ? rounds : 25;

    [Fact]
    public void RandomEdits_AreSavedAsTheyLook()
    {
        var random = new Random(7);
        for (var round = 0; round < Rounds; round++)
        {
            var session = Session();
            session.NewBlank();
            for (var step = 0; step < 14; step++)
            {
                SketchPoint Any() => P(random.Next(-15, 16) * 3, random.Next(-10, 11) * 3);
                var ids = Ids(session);
                var one = ids[random.Next(ids.Count)];
                try
                {
                    switch (random.Next(9))
                    {
                        case 0 or 1: session.AddLine(Any(), Any()); break;
                        case 2: session.AddCircle(Any(), random.Next(3, 15)); break;
                        case 3: session.AddArc(Any(), Any(), Any()); break;
                        case 4 or 5:
                            var at = P(Any().X + 0.7, Any().Y + 0.4);
                            var fill = (GlyphFill)random.Next(3);
                            var seen = Visible();
                            var was = PaintedSymbol.Data(session.Glyph) + session.Origin;
                            session.Fill(at.X, at.Y, fill);
                            Assert.Equal(fill, session.FillAt(at.X, at.Y));
                            var lost = seen.Except(Visible()).ToList();
                            Assert.True(lost.Count == 0, $"round {round}: {fill} at {at} hides {string.Join(", ", lost)}\n{was}\n{PaintedSymbol.Data(session.Glyph)}{session.Origin}");
                            break;
                        case 6: session.Move([one], random.Next(-9, 10), random.Next(-9, 10)); break;
                        case 7: if (ids.Count > 3) session.Delete([one]); break;
                        case 8: if (step == 9) session.Resize(session.Glyph.Width * 1.5, session.Glyph.Height, false); break;
                    }
                }
                catch (FormatException)
                {
                    // No loop there, or no arc.
                }

                Assert.Equal(session.Shapes.Count, Ids(session).Distinct().Count());

                // Places on lines that no fill covers.
                List<SketchPoint> Visible() => session.Shapes.SelectMany(s => new[] { 0.13, 0.37, 0.61, 0.89 }.Select(t => Curve.Of(s)!.At(t)))
                    .Where(p => PaintedSymbol.ColorAt(session.Glyph, p.X - session.Origin.X, p.Y - session.Origin.Y) == 's').ToList();
            }

            var glyph = session.Glyph;
            PaintedSymbol.AssertSame(glyph, Reopened(session), name: $"round {round}");
            session.Open(session.Name);
            session.Move(Ids(session), 10, 0);
            session.Move(Ids(session), -10, 0);
            PaintedSymbol.AssertSame(glyph, session.Glyph, session.Origin, $"round {round} again");
        }
    }

    // ------------------------------------------------------------ many lines

    /// <summary>A grid of lines 2 apart, with zero in the middle.</summary>
    private SymbolSession Grid(int each) => Opened($$"""{ "data": "{{string.Join(" ", Enumerable.Range(0, each).Select(i =>
        $"M {i * 2 - each} {-each} L {i * 2 - each} {each} M {-each} {i * 2 - each} L {each} {i * 2 - each}"))}}" }""", "", each * 2, each * 2);

    [Fact]
    public void Fill_FindsAnAreaAmongManyCrossingLines_InAReasonableTime()
    {
        var session = Grid(150);
        var time = System.Diagnostics.Stopwatch.StartNew();
        session.Fill(1, 1, GlyphFill.Solid);
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(5), $"{time.Elapsed}");
        Assert.Equal(GlyphFill.Solid, session.FillAt(1, 1));
        Assert.Equal(GlyphFill.None, session.FillAt(3, 1));
    }

    [Fact]
    public void Fill_GivesUp_WhenLinesCrossTooOften()
    {
        var session = Grid(230);
        var before = session.Glyph;
        Assert.Contains("Too many lines", Assert.Throws<FormatException>(() => session.Fill(1, 1, GlyphFill.Solid)).Message);
        Assert.Same(before, session.Glyph);
    }
}
