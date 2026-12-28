using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

/// <summary>Snapping, dimensions and lining things up.</summary>
public class SymbolMeasuringTests
{
    private static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("SBPLUS_ROUNDS"), out var rounds) ? rounds : 25;
    private const string NoFolder = "/no/such/folder";

    private static SketchPoint P(double x, double y) => new(x, y);

    /// <summary>A session with a frame of 90 by 60: 1 top, 2 right, 3 bottom, 4 left.</summary>
    private static SymbolSession Framed()
    {
        var session = new SymbolSession(NoFolder, SymbolCatalog.BuiltIn);
        session.NewBlank();
        return session;
    }

    private static SymbolSession Empty()
    {
        var session = Framed();
        session.Delete([1, 2, 3, 4]);
        return session;
    }

    private static SketchLine Line(SymbolSession session, int id) => (SketchLine)session.Shapes.Single(s => s.Id == id);

    private static T Shape<T>(SymbolSession session, int id) where T : SketchShape => (T)session.Shapes.Single(s => s.Id == id);

    private static void Same(SketchPoint expected, SketchPoint actual)
    {
        Assert.Equal(expected.X, actual.X, tolerance: 1e-6);
        Assert.Equal(expected.Y, actual.Y, tolerance: 1e-6);
    }

    // ------------------------------------------------------------ snapping

    [Theory]
    [InlineData(-44, -29, SnapKind.End, -45, -30)]
    [InlineData(1, -28, SnapKind.Middle, 0, -30)]
    [InlineData(1, 1, SnapKind.Center, 0, 0)]
    [InlineData(9, 1, SnapKind.Quadrant, 10, 0)]
    [InlineData(20.5, -28.5, SnapKind.Intersection, 20, -30)]
    [InlineData(-31, -29, SnapKind.OnLine, -30, -30)]
    [InlineData(-31, -20, SnapKind.Grid, -30, -21)]
    public void WithoutAStart_PointsComeBeforeLines_AndLinesBeforeTheGrid(double x, double y, SnapKind kind, double toX, double toY)
    {
        var session = Framed();
        session.AddCircle(P(0, 0), 10);
        session.AddLine(P(20, -35), P(20, 7));
        var snap = session.SnapTo(x, y, new SnapOptions(3, Grid: 3));
        Assert.Equal(kind, snap.Kind);
        Same(P(toX, toY), snap.At);
    }

    [Fact]
    public void SnappingCanBeLimited()
    {
        var session = Framed();
        Assert.Equal(new SnapPoint(P(1, -7), SnapKind.None), session.SnapTo(1, -7, new SnapOptions(3)));
        Assert.Equal(SnapKind.OnLine, session.SnapTo(1, -29, new SnapOptions(3, Points: false)).Kind);
        Assert.Equal(SnapKind.None, session.SnapTo(1, -29, new SnapOptions(3, Except: [1])).Kind);
        // Where the line starts is no place for its end.
        Assert.NotEqual(SnapKind.End, session.SnapTo(-44.5, -30, new SnapOptions(3, From: P(-45, -30))).Kind);
    }

    [Fact]
    public void ALine_SnapsSquareToLinesAndTouchesCircles()
    {
        var session = Empty();
        session.AddLine(P(0, 0), P(40, 20));
        var foot = session.SnapTo(17, 7, new SnapOptions(3, From: P(10, 20)));
        Assert.Equal(SnapKind.Perpendicular, foot.Kind);
        Assert.Equal(P(10, 20), foot.GuideFrom);
        Same(P(16, 8), foot.At);

        session = Empty();
        session.AddCircle(P(0, 0), 10);
        var touch = session.SnapTo(5.5, -8, new SnapOptions(2, From: P(20, 0)));
        Assert.Equal(SnapKind.Tangent, touch.Kind);
        Same(P(5, -Math.Sqrt(75)), touch.At);
        var square = session.SnapTo(6, 8.5, new SnapOptions(2, From: P(12, 16)));
        Assert.Equal(SnapKind.Perpendicular, square.Kind);
        Same(P(6, 8), square.At);
        Assert.Equal(SnapKind.Quadrant, session.SnapTo(1, -10, new SnapOptions(3, From: P(20, 0))).Kind);
    }

    [Fact]
    public void AnAngle_EndsOnTheGrid_OnALine_OrLevelWithAPoint()
    {
        var session = Empty();
        var snap = session.SnapTo(31, 0.8, new SnapOptions(2, From: P(0, 0), Grid: 3));
        Assert.Equal(new SnapPoint(P(30, 0), SnapKind.Angle, P(0, 0)), snap);
        snap = session.SnapTo(20.3, -19.6, new SnapOptions(2, From: P(0, 0), Grid: 3));
        Assert.Equal(SnapKind.Angle, snap.Kind);
        Same(P(21, -21), snap.At);
        Same(P(0, -14.2), session.SnapTo(0.3, -14.2, new SnapOptions(2, From: P(0, 0))).At);
        Assert.Equal(SnapKind.None, session.SnapTo(20, 0.8, new SnapOptions(2, From: P(0, 0), AngleStep: 0)).Kind);
        // Close to the start, not every place is at an angle.
        Assert.Equal(SnapKind.Grid, session.SnapTo(9, 3.4, new SnapOptions(2, From: P(0, 0), Grid: 3)).Kind);

        session.AddLine(P(40, -20), P(43, 20));
        snap = session.SnapTo(40.5, 0.5, new SnapOptions(2, From: P(0, 0), Grid: 3, Points: false));
        Assert.Equal(SnapKind.Angle, snap.Kind);
        Same(P(41.5, 0), snap.At);

        session = Empty();
        session.AddLine(P(20, -31), P(26, -40));
        snap = session.SnapTo(19.2, 0.5, new SnapOptions(2, From: P(0, 0), Grid: 3));
        Assert.Equal((SnapKind.Angle, P(20, -31)), (snap.Kind, snap.GuideFrom));
        Same(P(20, 0), snap.At);
    }

    [Fact]
    public void ALine_SnapsParallelAndSquareToASlantedOne()
    {
        var session = Empty();
        session.AddLine(P(0, 0), P(70, 20));
        var along = session.SnapTo(35.1, 49.8, new SnapOptions(2, From: P(0, 40)));
        Assert.Equal(SnapKind.Angle, along.Kind);
        Assert.Equal(20.0 / 70, (along.At.Y - 40) / along.At.X, 9);
        Same(P(36, 40 + 36 * 20.0 / 70), session.SnapTo(35.1, 49.8, new SnapOptions(2, From: P(0, 40), Grid: 3)).At);
        var square = session.SnapTo(-10.2, 74.9, new SnapOptions(2, From: P(0, 40))).At;
        Assert.Equal(-70.0 / 20, (square.Y - 40) / square.X, 9);
    }

    // ------------------------------------------------------------ dimensions

    private static string Text(SketchDimension d) => $"{d.Kind} {Math.Round(d.Value, 3)} {d.Reference}";

    [Fact]
    public void Dimensions_AreFewAndUseful()
    {
        var session = Framed();
        Assert.Equal(["Width 90 ", "Height 60 "], session.Dimensions([]).Select(Text));
        Assert.Equal(["Length 90 ", "Angle 0 ", "Distance 60 3"], session.Dimensions([1]).Select(Text));
        var upright = session.AddLine(P(15, 10), P(15, -10));
        Assert.Equal(["Angle 90 ", "Distance 30 2", "Distance 60 4", "Length 20 "], session.Dimensions([upright]).Select(Text).Order());
        var slanted = session.AddLine(P(-20, 10), P(0, 0));
        Assert.Equal(["Length 22.361 ", "Angle 26.565 "], session.Dimensions([slanted]).Select(Text));
        var beside = session.AddLine(P(-20, 0), P(0, -10));
        Assert.Contains($"Distance 8.944 {beside}", session.Dimensions([slanted]).Select(Text));
        Assert.Equal([$"Distance 8.944 {slanted}"], session.Dimensions([slanted, beside]).Select(Text));
        Assert.Equal(["Angle 90 1"], session.Dimensions([1, 2]).Select(Text));
        Assert.Empty(session.Dimensions([1, 2, 3]));
        Assert.Equal(2, session.Dimensions([77]).Count); // As if nothing is selected.

        var circle = session.AddCircle(P(-30, 5), 4);
        Assert.Equal(["Radius 4 ", "Distance 15 4", "Distance 25 3"], session.Dimensions([circle]).Select(Text));
        var text = session.AddText(P(20, 0), "a", 8);
        Assert.Equal([$"Distance 5 {upright}", "Distance 30 1"], session.Dimensions([text]).Select(Text));
    }

    [Fact]
    public void Dimensions_GoToTheEdgeOfTheDrawing_WhereNoLineIsNear()
    {
        var session = Empty();
        var big = session.AddCircle(P(0, 0), 30);
        Assert.Equal(["Radius 30 "], session.Dimensions([big]).Select(Text));
        var small = session.AddCircle(P(5, 5), 5);
        Assert.Equal(["Radius 5 ", "Distance 35 ", "Distance 35 "], session.Dimensions([small]).Select(Text));
        var line = session.AddLine(P(-10, 10), P(10, 10));
        var dimensions = session.Dimensions([line]).Where(d => d.Kind == DimensionKind.Distance).ToList();
        Assert.Equal([40.0, 20.0], dimensions.Select(d => d.Value).OrderByDescending(v => v));
        session.SetDimension(dimensions.Single(d => d.Value == 20), 25);
        Assert.Equal(5, Line(session, line).Start.Y, 9);
    }

    [Fact]
    public void AnAngle_IsShownWhereTheLineGoesUp_AndCountsCounterclockwise()
    {
        var session = Empty();
        foreach (var (start, end, angle, corner) in new[]
                 {
                     (P(0, 0), P(10, -10), 45.0, P(0, 0)), (P(10, -10), P(0, 0), 45, P(0, 0)), (P(0, 0), P(10, 10), 135, P(10, 10)),
                     (P(10, 0), P(0, 0), 0, P(0, 0)), (P(0, 0), P(0, 10), 90, P(0, 10)),
                 })
        {
            var d = session.Dimensions([session.AddLine(start, end)]).Single(x => x.Kind == DimensionKind.Angle);
            Assert.Equal(angle, d.Value, 9);
            Assert.Equal(corner, d.Center);
            // What is drawn between the legs is that angle.
            var turned = (Math.Atan2(-(d.To.Y - corner.Y), d.To.X - corner.X) - Math.Atan2(-(d.From.Y - corner.Y), d.From.X - corner.X)) * 180 / Math.PI;
            Assert.Equal(angle, turned, 6);
        }
    }

    [Fact]
    public void SettingALength_KeepsTheStart_AndTheCorner()
    {
        var session = Framed();
        session.SetDimension(session.Dimensions([1])[0], 100);
        Assert.Equal((P(-45, -30), P(55, -30), P(55, -30)), (Line(session, 1).Start, Line(session, 1).End, Line(session, 2).Start));
        session.SetDimension(session.Dimensions([1])[1], 10);
        Assert.Equal(P(-45, -30), Line(session, 1).Start);
        Assert.Equal(Line(session, 1).End, Line(session, 2).Start);
        Assert.Equal(GlyphFill.Body, session.FillAt(0, 0));
    }

    [Fact]
    public void SettingWhatCannotBe_SaysWhy()
    {
        var session = Framed();
        var circle = session.AddCircle(P(0, 0), 10);
        var arc = session.AddArc(P(-45, -30), P(45, -30), P(0, -40));
        var look = session.Glyph;
        void Fails(SketchDimension d, double value) => Assert.NotEmpty(Assert.Throws<FormatException>(() => session.SetDimension(d, value)).Message);
        var line = session.Dimensions([1]);
        Fails(line[0], 0);
        Fails(line[0], -5);
        Fails(line[0], double.NaN);
        Fails(line[0], 0.01);
        Fails(line[0], 1e9);
        Fails(line[1], 180);
        Fails(line[1], -1);
        Fails(session.Dimensions([1, 2])[0], 180);
        Fails(session.Dimensions([circle])[0], 0);
        Fails(session.Dimensions([arc])[0], 40); // Half the frame is 45.
        Fails(session.Dimensions([])[0], 1e5);
        Fails(session.Dimensions([])[1], 0);
        var gone = session.Dimensions([circle])[0];
        session.Delete([circle]);
        Fails(gone, 5);
        session.Undo();
        Assert.Equal(look.Paths, session.Glyph.Paths);
    }

    [Fact]
    public void WidthAndHeight_StretchTheDrawingOneWay()
    {
        var session = Framed();
        session.AddPort(45, 0, Side.Right);
        session.SetDimension(session.Dimensions([])[0], 120);
        Assert.Equal((120, 60, 60), (session.Glyph.Width, session.Glyph.Height, session.Glyph.Ports[0].X));
        session.SetDimension(session.Dimensions([])[1], 33.3333);
        Assert.Equal((120, 33.3333), (session.Glyph.Width, session.Glyph.Height));
        Assert.Equal(33.3333, session.Dimensions([])[1].Value, 6);
    }

    /// <summary>The same dimension measured again: of the same shapes, to the same thing, on the same side.</summary>
    private static double Again(SymbolSession session, IReadOnlyList<int> selected, SketchDimension d)
    {
        var u = (X: d.To.X - d.From.X, Y: d.To.Y - d.From.Y);
        var found = session.Dimensions(selected).Where(o => o.Kind == d.Kind && o.Reference == d.Reference
            && (d.Kind != DimensionKind.Distance || (o.To.X - o.From.X) * u.X + (o.To.Y - o.From.Y) * u.Y > 0.99 * d.Value * o.Value)).ToList();
        // Another line can have come nearer; then the distance to the one it was set to is checked.
        if (found.Count == 0 && d.Reference is { } reference) found = session.Dimensions([reference, selected[0]]).ToList();
        if (found.Count == 0 && d.Kind == DimensionKind.Distance)
        {
            var shape = session.Shapes.Single(s => s.Id == d.Shapes[0]);
            var place = shape is SketchText text ? text.At : Curve.Of(shape)! is { IsLine: false } round ? round.Center : Curve.Of(shape)!.At(0.5);
            return ((d.To.X - place.X) * u.X + (d.To.Y - place.Y) * u.Y) / d.Value;
        }

        return found.Count == 1 ? found[0].Value : double.NaN;
    }

    [Fact]
    public void EveryDimension_GetsTheValueAsked_OrSaysWhyNot()
    {
        var random = new Random(3);
        int set = 0, refused = 0;
        for (var round = 0; round < Rounds * 16; round++)
        {
            SketchPoint Any() => P(random.Next(-60, 61), random.Next(-40, 41));
            var session = round % 2 == 0 ? Framed() : Empty();
            var last = Any();
            for (var i = 0; i < 6; i++)
            {
                try
                {
                    switch (random.Next(5))
                    {
                        case 0: session.AddLine(last, last = Any()); break;
                        case 1: var level = Any(); session.AddLine(last, last = random.Next(2) == 0 ? P(level.X, last.Y) : P(last.X, level.Y)); break;
                        case 2: session.AddCircle(Any(), random.Next(2, 20)); break;
                        case 3: session.AddArc(last, last = Any(), Any()); break;
                        case 4: session.AddText(Any(), "{Mark}", 8); break;
                    }
                }
                catch (FormatException)
                {
                    // Too short or in line.
                }
            }

            var ids = session.Shapes.Select(s => s.Id).ToList();
            if (ids.Count < 2) continue;
            foreach (var selected in new int[][] { [], [ids[random.Next(ids.Count)]], [ids[random.Next(ids.Count)], ids[random.Next(ids.Count)]] })
            {
                foreach (var dimension in session.Dimensions(selected))
                {
                    var value = dimension.Kind == DimensionKind.Angle ? random.Next(1, 180) : random.Next(1, 80) * 1.5;
                    var before = session.Glyph;
                    try
                    {
                        session.SetDimension(dimension, value);
                    }
                    catch (FormatException)
                    {
                        refused++;
                        Assert.Same(before, session.Glyph);
                        continue;
                    }

                    set++;
                    var again = Again(session, selected.Distinct().ToArray(), dimension);
                    Assert.True(Math.Abs(again - value) < 2e-4, $"round {round}: {dimension} set to {value} is {again}\n{string.Join("\n", session.Shapes)}");
                    if (session.CanUndo && !ReferenceEquals(before, session.Glyph)) session.Undo();
                }
            }
        }

        Assert.True(refused < set / 5, $"{refused} of {set + refused} refused");
    }

    // ------------------------------------------------------------ lining up

    private static double Angle(SymbolSession session, int id) => session.Dimensions([id]).Single(d => d.Kind == DimensionKind.Angle).Value;

    [Fact]
    public void Level_TurnsALooseLineAroundItsMiddle_AndAJoinedOneAroundItsCorner()
    {
        var session = Empty();
        var loose = session.AddLine(P(0, 0), P(8, 6));
        session.Align(AlignKind.Horizontal, [loose]);
        Same(P(-1, 3), Line(session, loose).Start);
        Same(P(9, 3), Line(session, loose).End);
        session.Align(AlignKind.Vertical, [loose]);
        Same(P(4, -2), Line(session, loose).Start);

        var next = session.AddLine(Line(session, loose).End, P(14, 9));
        session.Align(AlignKind.Horizontal, [next]);
        Same(P(4, 8), Line(session, next).Start);
        Assert.Equal((90, 0), (Angle(session, loose), Angle(session, next)));
        var before = session.Glyph;
        session.Align(AlignKind.Horizontal, [next]); // Already is.
        Assert.Same(before, session.Glyph);
    }

    [Fact]
    public void Level_KeepsAClosedShapeClosed()
    {
        var session = Framed();
        session.MoveGrip(session.Grips([1])[1], 45, -36);
        session.Align(AlignKind.Horizontal, [1]);
        Assert.Equal((P(-45, -33), P(45, -33), P(45, -33)), (Line(session, 1).Start, Line(session, 1).End, Line(session, 2).Start));
        Assert.Equal(GlyphFill.Body, session.FillAt(0, 0));
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Horizontal, [session.AddCircle(P(0, 0), 5)]));
    }

    [Fact]
    public void ParallelAndSquare_FollowTheFirstOne()
    {
        var session = Empty();
        var first = session.AddLine(P(0, 0), P(40, 30));
        var second = session.AddLine(P(0, 20), P(50, 20));
        var third = session.AddLine(P(0, 60), P(0, 80));
        session.Align(AlignKind.Parallel, [first, second, third]);
        Assert.Equal((P(0, 0), P(40, 30)), (Line(session, first).Start, Line(session, first).End));
        Assert.Equal(Angle(session, first), Angle(session, second), 6);
        Assert.Equal(Angle(session, first), Angle(session, third), 6);
        Assert.Equal(50, Curve.Distance(Line(session, second).Start, Line(session, second).End), 9);
        session.Align(AlignKind.Perpendicular, [first, second]);
        Assert.Equal(90, session.Dimensions([first, second]).Single().Value, 6);
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Parallel, [first]));

        // A triangle has no two parallel sides.
        session = Empty();
        int a = session.AddLine(P(0, 0), P(30, 0)), b = session.AddLine(P(30, 0), P(10, 20)), c = session.AddLine(P(10, 20), P(0, 0));
        var before = session.Glyph;
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Parallel, [a, b, c]));
        Assert.Same(before, session.Glyph);
    }

    [Fact]
    public void EqualLength_GoesForLinesAndCircles()
    {
        var session = Empty();
        var first = session.AddLine(P(0, 0), P(0, 30));
        var next = session.AddLine(P(0, 30), P(10, 30));
        session.Align(AlignKind.EqualLength, [first, next]);
        Assert.Equal(P(30, 30), Line(session, next).End);
        int one = session.AddCircle(P(0, 0), 5), two = session.AddCircle(P(9, 9), 2);
        session.Align(AlignKind.EqualLength, [one, two]);
        Assert.Equal(5, Shape<SketchCircle>(session, two).Radius);
        Assert.Throws<FormatException>(() => session.Align(AlignKind.EqualLength, [one, first]));
    }

    [Fact]
    public void Tangent_MovesALooseShape_AndRoundsAJoinedOne()
    {
        var session = Empty();
        var line = session.AddLine(P(0, 0), P(40, 0));
        var circle = session.AddCircle(P(20, 9), 5);
        session.Align(AlignKind.Tangent, [line, circle]);
        Same(P(20, 5), Shape<SketchCircle>(session, circle).Center);
        var other = session.AddCircle(P(20, 30), 10);
        session.Align(AlignKind.Tangent, [circle, other]);
        Same(P(20, 20), Shape<SketchCircle>(session, other).Center);
        var inside = session.AddCircle(P(20, 21), 3);
        session.Align(AlignKind.Tangent, [other, inside]);
        Same(P(20, 27), Shape<SketchCircle>(session, inside).Center);
        var above = session.AddLine(P(0, -8), P(40, -8));
        session.Align(AlignKind.Tangent, [circle, above]);
        Same(P(0, 0), Line(session, above).Start);
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Tangent, [line, above]));

        // An arc from the end of a line: a quarter circle that goes on smoothly.
        session = Empty();
        line = session.AddLine(P(0, 0), P(20, 0));
        var arc = session.AddArc(P(30, 10), P(20, 0), P(28, 3));
        session.Align(AlignKind.Tangent, [line, arc]);
        var round = Shape<SketchArc>(session, arc);
        Same(P(20, 10), Curve.Of(round)!.Center);
        Assert.Equal((10, false, false), (Math.Round(round.RadiusX, 6), round.IsLarge, round.IsClockwise));
        session.MoveGrip(session.Grips([line]).Single(g => g.Kind == GripKind.Start), 0, -10);
        session.Align(AlignKind.Tangent, [arc, line]);
        Assert.Equal(P(20, 0), Line(session, line).End);
        Assert.Equal(0, Angle(session, line), 6);
    }

    [Fact]
    public void Join_BringsTheNearestEndsTogether()
    {
        var session = Empty();
        var first = session.AddLine(P(0, 0), P(20, 0));
        var arc = session.AddArc(P(40, 20), P(22, 3), P(35, 5));
        var third = session.AddLine(P(41, 22), P(41, 60));
        session.Align(AlignKind.Join, [first, arc, third]);
        Assert.Equal((P(20, 0), P(40, 20)), (Shape<SketchArc>(session, arc).End, Line(session, third).Start));
        Assert.Equal(P(20, 0), Line(session, first).End);
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Join, [first]));
        Assert.Throws<FormatException>(() => session.Align(AlignKind.Join, [first, session.AddCircle(P(0, 0), 5)]));
    }

    [Fact]
    public void AnArcThroughThreePoints_GoesThroughThem()
    {
        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            SketchPoint a = Any(), b = Any(), c = Any();
            if (SymbolSession.ArcThrough(a, b, c) is not { } arc) continue;
            var curve = Curve.Of(arc)!;
            Assert.Equal((a, b, 0), (curve.At(0), curve.At(1), arc.Id));
            Assert.True(curve.DistanceTo(c) < 1e-6, $"{a} {b} {c}");
        }

        Assert.Null(SymbolSession.ArcThrough(P(0, 0), P(10, 0), P(5, 0)));
        Assert.Null(SymbolSession.ArcThrough(P(0, 0), P(0, 0), P(5, 0)));
        SketchPoint Any() => P(random.Next(-50, 50), random.Next(-50, 50));
    }
}
