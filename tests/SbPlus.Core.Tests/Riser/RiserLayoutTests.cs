using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;
using Edge = Microsoft.Msagl.Drawing.Edge;

namespace SbPlus.Core.Tests.Riser;

public class RiserLayoutTests
{
    internal static readonly string[] SystemNames =
        ["one loop", "primary/secondary", "reverse return", "direct", "reverse", "equal", "loop off a loop", "floor and ceiling"];

    public static TheoryData<string> Systems
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in SystemNames) data.Add(name);
            return data;
        }
    }

    internal static Plant Get(string name) => name switch
    {
        "one loop" => Plant.OneLoop(),
        "primary/secondary" => Plant.PrimarySecondary(),
        "reverse return" => Plant.ReverseReturn(),
        "loop off a loop" => Plant.LoopOffLoop(),
        "floor and ceiling" => Plant.FloorAndCeiling(),
        _ => Plant.FourPumps(name),
    };

    private static double X(Graph g, string id) => g.FindNode(id).GeometryNode.Center.X;
    /// <summary>Height on screen: larger is higher up.</summary>
    private static double Y(Graph g, string id) => g.FindNode(id).GeometryNode.Center.Y;
    private static Edge Line(Graph g, string a, string b) =>
        g.Edges.Single(e => (e.Source == a && e.Target == b) || (e.Source == b && e.Target == a));

    private static List<(Edge Edge, Point A, Point B)> Pieces(Graph g) => g.Edges
        .SelectMany(e => ((Curve)e.GeometryEdge.Curve).Segments.Select(s => (e, s.Start, s.End))).ToList();

    [Theory, MemberData(nameof(Systems))]
    public void EveryLine_IsOrthogonal_AndRunsThroughNoComponent(string system)
    {
        var graph = Get(system).Draw();
        foreach (var (edge, a, b) in Pieces(graph))
        {
            Assert.True(Math.Abs(a.X - b.X) < 0.01 || Math.Abs(a.Y - b.Y) < 0.01, $"{edge.Source}-{edge.Target} is slanted");
        }

        Assert.Null(FirstLineThroughASymbol(graph));
    }

    internal static string? FirstLineThroughASymbol(Graph graph)
    {
        var drawn = graph.Nodes.ToDictionary(n => n, Drawn);
        foreach (var (edge, a, b) in Pieces(graph))
        {
            foreach (var node in graph.Nodes.Where(n => n != edge.SourceNode && n != edge.TargetNode))
            {
                var box = drawn[node];
                box = new Rectangle(new Point(box.Left + 0.5, box.Bottom + 0.5), new Point(box.Right - 0.5, box.Top - 0.5));
                if (box.Intersects(new Rectangle(a, b))) return $"{edge.Source}-{edge.Target} runs through {node.Id}";
            }
        }

        return null;
    }

    /// <summary>Two lines on top of each other would show a connection the model does not have.</summary>
    [Theory, MemberData(nameof(Systems))]
    public void NoTwoLines_ShareAStretch(string system) => Assert.Null(FirstOverlap(Get(system).Draw()));

    /// <summary>A tee faces the lines that are drawn to it, also between two pumps one above the other.</summary>
    [Theory, MemberData(nameof(Systems))]
    public void Tees_HaveAConnectionPoint_WhereEachLineArrives(string system)
    {
        var graph = Get(system).Draw();
        var tee = SymbolLibrary.Get(SymbolKind.Tee);
        var tees = graph.Nodes.Where(n => SymbolPlacement.Of(n)?.Glyph == tee).ToList();
        Assert.NotEmpty(tees);
        foreach (var node in tees)
        {
            var placement = SymbolPlacement.Of(node)!;
            var center = node.GeometryNode.Center;
            var points = tee!.Ports.Select(p => placement.Rotated(p.X, p.Y)).ToList();
            foreach (var edge in node.Edges)
            {
                var curve = edge.GeometryEdge.Curve;
                var end = edge.SourceNode == node ? curve.Start : curve.End;
                Assert.True(points.Any(p => Math.Abs(center.X + p.X - end.X) < 0.5 && Math.Abs(center.Y - p.Y - end.Y) < 0.5),
                    $"{edge.Source}-{edge.Target} misses the connection points of {node.Id}");
            }
        }
    }

    [Theory, MemberData(nameof(Systems))]
    public void PipeSizes_StayClearOfComponents(string system)
    {
        var graph = Get(system).Draw();
        Assert.NotEmpty(RiserDiagram.Of(graph)!.Texts);
        foreach (var text in RiserDiagram.Of(graph)!.Texts)
            Assert.All(graph.Nodes, n => Assert.False(n.GeometryNode.BoundingBox.Contains(text.Center), $"{text.Text} on {n.Id}"));
    }

    /// <summary>One checked system, a loose end and a separate piece: all of them happen in real models.</summary>
    [Fact]
    public void IncompleteSystems_StillDraw()
    {
        var graph = new Plant().Chiller("CH-1").Load("AHU-1", 1).Load("AHU-2", 2).Load("AHU-9", 2).Tee("s", "loose", "x", "y")
            .Supply("CH-1 s AHU-1").Supply("s AHU-2").Supply("s loose").Supply("x y").Supply("y AHU-9").Draw();
        Assert.Null(FirstOverlap(graph));
        Assert.All(graph.Nodes, n => Assert.False(double.IsNaN(n.GeometryNode.Center.X + n.GeometryNode.Center.Y)));
    }

    /// <summary>Models are modelled wrongly too: whatever is connected to whatever, something is drawn.</summary>
    [Fact]
    public void AnyConnections_DrawWithoutFailing()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var plant = new Plant().Chiller("CH-1").Load("L0", 1);
            var ids = new List<string> { "CH-1", "L0" };
            for (var i = 1; i < 3 + random.Next(16); i++)
            {
                var id = $"n{i}";
                _ = random.Next(8) switch
                {
                    0 => plant.Chiller(id),
                    1 => plant.Pump(id),
                    2 => plant.Valve(id),
                    3 or 4 => plant.Load(id, random.Next(1, 5), random.Next(3) == 0 ? NodeRole.HeatTransfer : NodeRole.Load),
                    _ => plant.Tee(id),
                };
                ids.Add(id);
            }

            var lines = new HashSet<(int, int)>();
            for (var i = 0; i < ids.Count * 3 / 2; i++)
            {
                int a = random.Next(ids.Count), b = random.Next(ids.Count);
                if (a == b || !lines.Add((Math.Min(a, b), Math.Max(a, b)))) continue;
                _ = random.Next(2) == 0 ? plant.Supply($"{ids[a]} {ids[b]}") : plant.Return($"{ids[a]} {ids[b]}");
            }

            if (lines.Count == 0) continue;
            var problem = Record.Exception(() =>
            {
                var system = plant.Build();
                // A third without flow, a third with flow everywhere, a third with some lines unknown.
                if (seed % 3 > 0) system = Plant.WithFlow(system, _ => (FlowSense)(seed % 3 == 1 ? 1 + random.Next(2) : random.Next(3)));
                var graph = Plant.Draw(system);
                Assert.All(graph.Nodes, n => Assert.True(double.IsFinite(n.GeometryNode.Center.X + n.GeometryNode.Center.Y)));
                Assert.All(graph.Edges, e => Assert.NotNull(e.GeometryEdge.Curve));
            });
            Assert.True(problem is null, $"seed {seed}: {problem}");
        }
    }

    [Fact]
    public void LargeSystem_IsLaidOutQuickly()
    {
        var plant = new Plant().Chiller("CH-1").Tee("s0", "r0").Supply("CH-1 s0").Return("r0 CH-1");
        for (var i = 1; i <= 200; i++)
            plant.Load($"L{i}", 1 + i / 10).Tee($"s{i}", $"r{i}").Supply($"s{i - 1} s{i} L{i}").Return($"L{i} r{i} r{i - 1}");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        plant.Draw();
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 10);
    }

    internal static string? FirstOverlap(Graph graph)
    {
        var pieces = Pieces(graph);
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var (e, a, b) = pieces[i];
                var (f, c, d) = pieces[j];
                if (e == f) continue;
                var shared = Overlap(a.X, b.X, c.X, d.X, a.Y, b.Y, c.Y, d.Y) + Overlap(a.Y, b.Y, c.Y, d.Y, a.X, b.X, c.X, d.X);
                if (shared >= 0.5) return $"{e.Source}-{e.Target} lies on {f.Source}-{f.Target}";
            }
        }

        return null;

        static double Overlap(double a, double b, double c, double d, double a2, double b2, double c2, double d2) =>
            Math.Abs(a2 - b2) < 0.01 && Math.Abs(c2 - d2) < 0.01 && Math.Abs(a2 - c2) < 0.5
                ? Math.Max(0, Math.Min(Math.Max(a, b), Math.Max(c, d)) - Math.Max(Math.Min(a, b), Math.Min(c, d)))
                : 0;
    }

    [Theory, MemberData(nameof(Systems))]
    public void Components_DoNotOverlap(string system) => Assert.Null(FirstCollision(Get(system).Draw()));

    /// <summary>Two symbols on top of each other.</summary>
    /// <summary>What a node covers on the drawing: the box of a valve is half empty.</summary>
    private static Rectangle Drawn(Node node)
    {
        if (SymbolPlacement.Of(node) is not { Glyph: not null } placement) return node.GeometryNode.BoundingBox;
        var (center, drawn) = (node.GeometryNode.Center, GlyphOutline.Drawn(placement));
        return new Rectangle(new Point(center.X + drawn.Left, center.Y - drawn.Bottom), new Point(center.X + drawn.Right, center.Y - drawn.Top));
    }

    internal static string? FirstCollision(Graph graph)
    {
        var nodes = graph.Nodes.ToList();
        var drawn = nodes.Select(Drawn).ToList();
        for (var i = 0; i < nodes.Count; i++)
            for (var j = i + 1; j < nodes.Count; j++)
                if (drawn[i].Intersects(drawn[j])) return $"{nodes[i].Id} on {nodes[j].Id}";
        return null;
    }

    [Fact]
    public void PlantIsBelowAllFloors_AndLoadsStandOnTheirLevel_InEvenRows()
    {
        var graph = Plant.PrimarySecondary().Draw();
        var floors = RiserDiagram.Of(graph)!.Floors;
        Assert.Equal(["Level 3", "Level 2", "Level 1"], floors.Select(f => f.Name));

        for (var level = 1; level <= 3; level++)
        {
            var floor = floors.Single(f => f.Name == $"Level {level}").Y;
            Assert.True(Y(graph, $"AHU-{level}") > floor);
            if (level < 3) Assert.True(Y(graph, $"AHU-{level}") < floors.Single(f => f.Name == $"Level {level + 1}").Y);
        }

        Assert.All(new[] { "CH-1", "CH-2", "P-1", "P-4" }, id => Assert.True(Y(graph, id) < floors.Min(f => f.Y)));
        Assert.Equal(Y(graph, "AHU-3") - Y(graph, "AHU-2"), Y(graph, "AHU-2") - Y(graph, "AHU-1"), 3);
        Assert.True(X(graph, "CH-1") < X(graph, "P-1") && X(graph, "P-1") < X(graph, "P-3") && X(graph, "P-3") < X(graph, "AHU-1"));
    }

    [Fact]
    public void SupplyRiserIsLeftOfTheReturnRiser_AndTheReturnIsBrokenAtCrossings()
    {
        var graph = Plant.PrimarySecondary().Draw();
        Assert.True(X(graph, "s1") < X(graph, "r1"));

        var crossings = RiserDiagram.Of(graph)!.Crossings;
        Assert.Equal(2, crossings.Count);
        Assert.All(crossings, c => Assert.Equal(X(graph, "r1"), c.At.X, 3));
    }

    [Fact]
    public void Bypass_DropsStraightDown()
    {
        var graph = Plant.PrimarySecondary().Draw();
        Assert.Equal(X(graph, "d"), X(graph, "x"), 3);
        Assert.Single(((Curve)Line(graph, "d", "x").GeometryEdge.Curve).Segments);
    }

    [Fact]
    public void DirectReturn_ConnectsTheSamePumpFirstOnBothSides()
    {
        var graph = Plant.FourPumps("direct").Draw();
        Assert.Equal(Y(graph, "P-1"), Y(graph, "a"), 3);
        Assert.Equal(Y(graph, "P-1"), Y(graph, "x"), 3);
        Assert.True(Y(graph, "P-1") > Y(graph, "P-2") && Y(graph, "P-3") > Y(graph, "P-4"));
    }

    [Fact]
    public void ReverseReturnPumps_EnterAtOneEndAndLeaveAtTheOther()
    {
        var graph = Plant.FourPumps("reverse").Draw();
        Assert.Equal(Y(graph, "P-1"), Y(graph, "a"), 3);
        Assert.Equal(Y(graph, "P-4"), Y(graph, "z"), 3);
        // The line to the far end has a track of its own, beside the header.
        var track = Pieces(graph).Where(p => p.Edge == Line(graph, "CH-1", "a")).Select(p => p.A.X).Max();
        Assert.True(((Curve)Line(graph, "CH-1", "a").GeometryEdge.Curve).Segments.Count > 3 && track <= X(graph, "a"));
    }

    [Fact]
    public void EqualLengthHeaders_SplitInTheMiddle_OnBothSides()
    {
        var graph = Plant.FourPumps("equal").Draw();
        var middle = (Y(graph, "P-1") + Y(graph, "P-4")) / 2;
        Assert.Equal(middle, Y(graph, "a"), 3);
        Assert.Equal(middle, Y(graph, "z"), 3);
        Assert.Equal((Y(graph, "P-1") + Y(graph, "P-2")) / 2, Y(graph, "b"), 3);
        Assert.Equal((Y(graph, "P-3") + Y(graph, "P-4")) / 2, Y(graph, "y"), 3);
    }

    [Theory]
    [InlineData(10.5, true)]
    [InlineData(13, false)]
    public void ASplitCountsAsEqual_OnlyWithinTheTolerance(double other, bool equal)
    {
        var graph = new Plant().Chiller("CH-1").Pump("P-1").Pump("P-2").Load("AHU-1", 1).Tee("a", "b")
            .Supply("CH-1 a P-1").Supply("a P-2", other).Supply("P-1 b").Supply("P-2 b", other).Supply("b AHU-1").Return("AHU-1 CH-1").Draw();
        var middle = (Y(graph, "P-1") + Y(graph, "P-2")) / 2;
        Assert.Equal(equal, Math.Abs(Y(graph, "a") - middle) < 0.01);
    }

    [Fact]
    public void ReverseReturnOnARiser_ComesDownAsAThirdPipe()
    {
        var graph = Plant.ReverseReturn().Draw();
        var home = Pieces(graph).Where(p => p.Edge == Line(graph, "r2", "CH-1")).ToList();
        // Up over the top unit, then down between the supply riser and the return collector.
        Assert.True(home.Max(p => Math.Max(p.A.Y, p.B.Y)) > Y(graph, "r2"));
        Assert.Contains(home, p => p.A.X == p.B.X && p.A.X > X(graph, "s1") && p.A.X < X(graph, "r1") && Math.Abs(p.A.Y - p.B.Y) > 100);
    }

    [Fact]
    public void ALoopFedByAnother_GrowsRightFromTheExchangersLevel_OnSharedFloors()
    {
        var graph = Plant.LoopOffLoop().Draw();
        Assert.True(X(graph, "HX-1") < X(graph, "P-3") && X(graph, "P-3") < X(graph, "t1") && X(graph, "t1") < X(graph, "FCU-1"));
        Assert.Equal(Y(graph, "HX-1"), Y(graph, "FCU-1"), 3);
        Assert.InRange(Y(graph, "FCU-2") - Y(graph, "AHU-1"), -8, 8);
        Assert.InRange(Y(graph, "FCU-3") - Y(graph, "AHU-2"), -8, 8);
        Assert.Equal(3, RiserDiagram.Of(graph)!.Floors.Count);
    }

    [Fact]
    public void AVerticalDrop_IsKeptForTheFloorMountedUnit_AndNotForTheCeilingHungOne()
    {
        var graph = Plant.FloorAndCeiling().Draw();
        Assert.Contains(Pieces(graph), p => p.Edge == Line(graph, "V-1", "AHU-1") && p.A.X == p.B.X && Math.Abs(p.A.Y - p.B.Y) > 10);
        var toCeiling = Pieces(graph).Last(p => p.Edge == Line(graph, "s", "FCU-1"));
        Assert.Equal(toCeiling.A.Y, toCeiling.B.Y, 3);
    }

    [Fact]
    public void EveryLineHasTheSameWeight_AndLabelsCarryTagFlowAndSize()
    {
        var graph = Plant.PrimarySecondary().Draw();
        Assert.All(graph.Edges, e => Assert.Equal(MsaglGraphAdapter.LineWidth, e.Attr.LineWidth));
        Assert.Equal("AHU-1\n160 GPM", graph.FindNode("AHU-1").LabelText);
        Assert.Contains(RiserDiagram.Of(graph)!.Texts, t => t.Text == "4\"");
    }

    [Fact]
    public void DeadEndsAndLoopsWithinAHeader_StillDraw()
    {
        var graph = Plant.OneLoop().Tee("stub", "m", "n").Supply("c stub").Supply("a m").Supply("m n").Supply("n b").Draw();
        Assert.All(graph.Edges, e => Assert.NotNull(e.GeometryEdge.Curve));
        Assert.All(graph.Nodes, n => Assert.False(double.IsNaN(n.GeometryNode.Center.X)));
    }

    [Fact]
    public void ASystemWithNoPlant_StillDraws()
    {
        var graph = new Plant().Pump("P-1").Load("AHU-1", 1).Load("AHU-2", 2).Tee("open", "s", "r", "out")
            .Supply("open P-1 s").Supply("s AHU-1").Supply("s AHU-2", 25).Return("AHU-1 r").Return("AHU-2 r", 25).Return("r out").Draw();
        Assert.True(Y(graph, "AHU-2") > Y(graph, "AHU-1"));
    }

    [Fact]
    public void TheOlderLayout_IsUsed_WhenRiserOrSymbolsAreOff()
    {
        var system = Plant.OneLoop().Build();
        Assert.Equal(LayoutDirection.Riser, LayoutSelector.Resolve(system, new DisciplineSettings()));
        Assert.Equal(LayoutDirection.ProcessLoop, LayoutSelector.Resolve(system, new DisciplineSettings { RiserLayout = false }));
        Assert.Equal(LayoutDirection.ProcessLoop, LayoutSelector.Resolve(system, new DisciplineSettings { UseComponentSymbols = false }));
    }

    /// <summary>Random trees of loads must never fail or lose a line, whatever the riser order.</summary>
    [Fact]
    public void RandomSystems_AlwaysDrawCompletely()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            var plant = new Plant().Chiller("CH-1").Chiller("CH-2").Tee("a", "r").Supply("CH-1 a").Supply("CH-2 a", 5 + random.Next(20))
                .Return("r CH-1").Return("r CH-2", 5 + random.Next(20));
            // Every joint is a tee, and the floors are served in no particular order.
            string s = "a", r = "r";
            var count = 2 + random.Next(8);
            for (var i = 0; i < count; i++)
            {
                plant.Load($"L{i}", random.Next(1, 5));
                if (i == count - 1)
                {
                    plant.Supply($"{s} L{i}").Return($"{r} L{i}");
                    break;
                }

                plant.Tee($"s{i}", $"r{i}").Supply($"{s} s{i}", 5 + random.Next(20)).Return($"{r} r{i}", 5 + random.Next(20));
                plant.Supply($"s{i} L{i}", 5 + random.Next(20)).Return($"r{i} L{i}", 5 + random.Next(20));
                (s, r) = ($"s{i}", $"r{i}");
            }

            var graph = plant.Draw();
            Assert.All(graph.Edges, e => Assert.False(double.IsNaN(e.GeometryEdge.Curve.Start.X + e.GeometryEdge.Curve.End.Y)));
            Assert.True(FirstOverlap(graph) is not { } overlap, $"seed {seed}: {FirstOverlap(graph)}");
            Assert.All(Pieces(graph), p => Assert.True(Math.Abs(p.A.X - p.B.X) < 0.01 || Math.Abs(p.A.Y - p.B.Y) < 0.01, $"slanted, seed {seed}: {p.Edge.Source}-{p.Edge.Target}"));
        }
    }

    /// <summary>A pump of one boiler stands beside that boiler, in line with the pumps of the others.</summary>
    [Theory]
    [InlineData(2, true, true, 0)]
    [InlineData(2, true, false, 0)]
    [InlineData(2, false, true, 0)]
    [InlineData(2, false, false, 0)]
    [InlineData(3, true, true, 0)]
    [InlineData(3, false, false, 0)]
    [InlineData(3, true, false, 1)]
    [InlineData(2, false, true, 1)]
    public void PumpOfOneBoiler_IsDrawnOnTheLineOfThatBoiler(int boilers, bool onReturn, bool otherSide, int without)
    {
        var graph = Plant.BoilerPumps(boilers, onReturn, otherSide, without: without).Draw();

        Assert.Null(FirstOverlap(graph));
        Assert.Null(FirstCollision(graph));
        Assert.Null(FirstLineThroughASymbol(graph));
        var pumps = Enumerable.Range(1, boilers - without).Select(i => graph.FindNode($"P-{i}")).ToList();
        for (var i = 0; i < pumps.Count; i++)
        {
            var boiler = graph.FindNode($"B-{i + 1}").GeometryNode.Center;
            Assert.Equal(boiler.Y, pumps[i].GeometryNode.Center.Y, 1);
            Assert.Equal(pumps[0].GeometryNode.Center.X, pumps[i].GeometryNode.Center.X, 1);
            // Supply leaves on the right and return comes in on the left, or on the right when it is alone.
            Assert.Equal(!onReturn || !otherSide, pumps[i].GeometryNode.Center.X > boiler.X);
            Assert.Equal(onReturn && !otherSide ? 2 : 0, SymbolPlacement.Of(pumps[i])!.QuarterTurns);
        }
    }

    [Fact]
    public void SharedPumpsOnTheReturn_PointWithTheFlow()
    {
        var graph = Plant.BoilerPumps(2, onReturn: false, otherSide: true).Draw();

        Assert.All(new[] { "HWP-1r", "HWP-2r" }, id => Assert.Equal(2, SymbolPlacement.Of(graph.FindNode(id))!.QuarterTurns));
    }

    /// <summary>A bypass can lie on the very line of a pump, where moving the pump along gains nothing.</summary>
    [Theory]
    [InlineData(true, "s1 r1")]
    [InlineData(false, "s1 rp")]
    public void ABypassOnThePumpLine_LeavesThePumpClearOfTheBoiler(bool onReturn, string bypass)
    {
        var graph = Plant.BoilerPumps(3, onReturn, otherSide: true).Supply(bypass).Draw();

        Rectangle pump = graph.FindNode("P-1").GeometryNode.BoundingBox, boiler = graph.FindNode("B-1").GeometryNode.BoundingBox;
        var gap = onReturn ? boiler.Left - pump.Right : pump.Left - boiler.Right;
        Assert.True(gap > 10, $"{gap} apart");
    }

    /// <summary>
    /// With the flow unknown, a pump on the return points towards the boilers it serves, and one on the
    /// supply away from them, also when it serves two of three or has a tank in between.
    /// </summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    public void PumpWithUnknownFlow_PointsAwayFromTheSupplySide(bool isReturn, bool shared, bool otherSide)
    {
        var p = new Plant().Chiller("B-1").Chiller("B-2").Chiller("B-3").Pump("P-1").Load("AHU-1", 1).Load("AHU-2", 2).Tee("t", "u", "l");
        Plant Line(string path) => isReturn ? p.Return(string.Join(" ", Enumerable.Reverse(path.Split(' ')))) : p.Supply(path);
        if (shared)
        {
            Line("B-1 t");
            Line("B-2 t P-1 u");
        }
        else
        {
            p.Load("TANK", 1, NodeRole.None);
            Line("B-1 TANK P-1 u");
            Line("B-2 u");
        }

        Line("B-3 u l AHU-1");
        Line("l AHU-2");
        if (otherSide)
        {
            p.Tee("x", "y", "z");
            foreach (var path in new[] { "B-1 x y z AHU-1", "B-2 x", "B-3 y", "z AHU-2" })
                _ = isReturn ? p.Supply(path) : p.Return(string.Join(" ", Enumerable.Reverse(path.Split(' '))));
        }

        var graph = p.Draw();
        var pump = graph.FindNode("P-1");
        var towards = shared ? "t" : "TANK";
        var line = graph.Edges.Single(e => (e.Source, e.Target) == ("P-1", towards) || (e.Source, e.Target) == (towards, "P-1"));
        var (a, b) = (line.GeometryEdge.Curve.Start, line.GeometryEdge.Curve.End);
        var end = (a - pump.GeometryNode.Center).Length < (b - pump.GeometryNode.Center).Length ? a : b;
        var (outX, outY) = SymbolPlacement.Of(pump)!.Rotated(1, 0);
        var side = (end.X - pump.GeometryNode.Center.X) * outX - (end.Y - pump.GeometryNode.Center.Y) * outY;
        Assert.True(isReturn ? side > 1 : side < -1, $"the outlet is {side} from the side of the boilers");
    }

    /// <summary>A strainer shows a direction, so it may not be turned round to make room.</summary>
    [Fact]
    public void AStrainer_HasAnInletAndAnOutlet() =>
        Assert.Equal([PortFlow.In, PortFlow.Out], SymbolLibrary.Get(SymbolKind.Strainer).Ports.Select(p => p.Flow));

    public static TheoryData<string, string> SystemsWithFlow
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var name in SystemNames.Concat(["chilled water", "boiler pumps on the return", "boiler pumps on the supply", "return only"]))
                foreach (var flow in new[] { "forward", "reversed", "at the pumps" }) data.Add(name, flow);
            return data;
        }
    }

    /// <summary>
    /// Lines with a known flow carry an arrow and are copies of the system's own, so the layout must
    /// find its way by what they connect. Nothing but the way symbols point depends on the flow.
    /// </summary>
    [Theory, MemberData(nameof(SystemsWithFlow))]
    public void KnownFlow_IsFollowedByThePumps_AndMovesNothing(string system, string flow)
    {
        var plain = system switch
        {
            "chilled water" => ChilledWater.Read(),
            "boiler pumps on the return" => Plant.BoilerPumps(3, true, true).Build(),
            "boiler pumps on the supply" => Plant.BoilerPumps(2, false, true).Build(),
            "return only" => Plant.BoilerPumps(2, true, false).Build(),
            _ => Get(system).Build(),
        };
        var pumps = plain.Nodes.Where(n => n.Role == NodeRole.Pump).Select(n => n.Id).ToHashSet();
        var graph = Plant.Draw(Plant.WithFlow(plain, e =>
            flow == "reversed" ? FlowSense.Reverse
            : flow == "forward" || pumps.Contains(e.SourceId) || pumps.Contains(e.TargetId) ? FlowSense.Forward
            : FlowSense.Unknown));

        var unknown = Plant.Draw(plain);
        Assert.All(graph.Nodes, n => Assert.True((n.GeometryNode.Center - unknown.FindNode(n.Id).GeometryNode.Center).Length < 0.01, $"{n.Id} moved"));
        Assert.Null(FirstOverlap(graph));
        Assert.Null(FirstCollision(graph));
        Assert.Null(FirstLineThroughASymbol(graph));
        foreach (var id in pumps)
        {
            var (center, placement) = (graph.FindNode(id).GeometryNode.Center, SymbolPlacement.Of(graph.FindNode(id))!);
            var (outX, outY) = placement.Rotated(1, 0);
            foreach (var edge in graph.FindNode(id).Edges.Where(e => EdgeFlow.Get((SysEdge)e.UserData) != FlowSense.Unknown))
            {
                Point a = edge.GeometryEdge.Curve.Start, b = edge.GeometryEdge.Curve.End;
                var end = (a - center).Length < (b - center).Length ? a : b;
                var leaves = (EdgeFlow.Get((SysEdge)edge.UserData) == FlowSense.Forward) == (edge.Source == id);
                var side = (end.X - center.X) * outX - (end.Y - center.Y) * outY;
                Assert.True(leaves ? side > 1 : side < -1, $"{edge.Source}-{edge.Target} at {id}: {side}");
            }
        }
    }

    /// <summary>Exchangers side by side with a secondary pump each: every pump points to the units it feeds.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void SecondaryPumpsOfParallelExchangers_PointAwayFromThem(int exchangers)
    {
        var p = new Plant().Chiller("CH-1").Load("FCU-1", 2).Load("FCU-2", 3);
        for (var i = 1; i <= exchangers; i++) p.Load($"HX-{i}", 1, NodeRole.HeatTransfer).Pump($"P-{i}").Tee($"a{i}", $"b{i}", $"c{i}", $"d{i}");
        for (var i = 1; i <= exchangers; i++)
        {
            p.Supply($"a{i} HX-{i} P-{i} c{i}").Return($"HX-{i} b{i}").Return($"d{i} HX-{i}");
            if (i > 1) p.Supply($"a{i - 1} a{i}").Return($"b{i} b{i - 1}").Supply($"c{i} c{i - 1}").Return($"d{i - 1} d{i}");
        }

        p.Tee("s", "r").Supply("CH-1 a1").Return("b1 CH-1").Supply("c1 s FCU-1").Supply("s FCU-2").Return("FCU-1 r d1").Return("FCU-2 r");
        var graph = p.Draw();
        for (var i = 1; i <= exchangers; i++)
        {
            var center = graph.FindNode($"P-{i}").GeometryNode.Center;
            var curve = Line(graph, $"P-{i}", $"HX-{i}").GeometryEdge.Curve;
            var end = (curve.Start - center).Length < (curve.End - center).Length ? curve.Start : curve.End;
            var (outX, outY) = SymbolPlacement.Of(graph.FindNode($"P-{i}"))!.Rotated(1, 0);
            Assert.True((end.X - center.X) * outX - (end.Y - center.Y) * outY < -1, $"P-{i} points at its exchanger");
        }
    }

    public static TheoryData<string, string> OwnSymbols
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var system in new[] { "chilled water", "boiler pumps", "primary/secondary", "floor and ceiling" })
                foreach (var flow in new[] { "forward", "reversed", "unknown" }) data.Add(system, flow);
            return data;
        }
    }

    /// <summary>A symbol file may leave the flow out. A pump, check valve or strainer drawn with it points like the built-in one.</summary>
    [Theory, MemberData(nameof(OwnSymbols))]
    public void OwnSymbolsWithoutAFlow_PointLikeTheBuiltInOnes(string system, string flow)
    {
        var graph = system switch
        {
            "chilled water" => ChilledWater.Read(),
            "boiler pumps" => Plant.BoilerPumps(3, true, true).Build(),
            _ => Get(system).Build(),
        };
        graph = WithDirectionalParts(graph);
        if (flow != "unknown") graph = Plant.WithFlow(graph, _ => flow == "forward" ? FlowSense.Forward : FlowSense.Reverse);

        var folder = Directory.CreateTempSubdirectory("sbplus").FullName;
        try
        {
            SymbolKind[] kinds = [SymbolKind.Pump, SymbolKind.CheckValve, SymbolKind.Strainer];
            foreach (var kind in kinds)
            {
                var glyph = SymbolLibrary.Get(kind)!;
                File.WriteAllText(Path.Combine(folder, $"{kind}.json"),
                    SymbolFile.Write(glyph with { Ports = glyph.Ports.Select(p => p with { Flow = PortFlow.Any }).ToList() }));
            }

            var catalog = SymbolCatalog.Load(folder);
            Assert.Equal(kinds.Length, catalog.CustomNames.Count);
            var (own, builtIn) = (Plant.Draw(graph, catalog), Plant.Draw(graph));
            var parts = builtIn.Nodes.Where(n => kinds.Any(k => SymbolPlacement.Of(n)?.Symbol == k.ToString())).ToList();
            Assert.Contains(parts, n => SymbolPlacement.Of(n)!.Symbol != nameof(SymbolKind.Pump));
            Assert.All(parts, n => Assert.True(
                SymbolPlacement.Of(n)!.QuarterTurns == SymbolPlacement.Of(own.FindNode(n.Id))!.QuarterTurns, $"{n.Id} points another way"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Puts a check valve or strainer in the place of every pipe that is a component of its own line.</summary>
    private static SystemGraph WithDirectionalParts(SystemGraph graph)
    {
        var pipes = 0;
        return graph with
        {
            Nodes = graph.Nodes.Select(n => n.Kind != NodeKind.Segment || pipes++ % 3 != 0 ? n : new SysNode
            {
                Id = n.Id, ElementId = n.ElementId, Kind = NodeKind.Apparatus, Name = n.Name, Category = "Pipe Accessories",
                Metadata = new Dictionary<string, object?> { ["Family"] = pipes % 2 == 0 ? "Check Valve" : "Y Strainer" },
            }).ToList(),
        };
    }
}
