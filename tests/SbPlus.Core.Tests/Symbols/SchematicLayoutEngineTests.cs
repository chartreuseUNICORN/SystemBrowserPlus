using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public class SchematicLayoutEngineTests
{
    private static readonly DisciplineSettings TopDown = new() { AutoProcessLayout = false };

    private static SysNode Node(string id, NodeKind kind, string category, string family, NodeRole role = NodeRole.None) => new()
    {
        Id = id, ElementId = id.GetHashCode() & 0xFFFF, Kind = kind, Category = category, Name = family, Role = role,
        Metadata = new Dictionary<string, object?> { [SymbolResolver.FamilyKey] = family },
    };

    private static SysNode Valve(string id, string family = "Gate Valve") =>
        Node(id, NodeKind.Apparatus, "Pipe Accessories", family);

    private static SysNode Tee(string id) => Node(id, NodeKind.Junction, "Pipe Fittings", "Tee");

    private static SysEdge Edge(string from, string to, bool? reversed = null) => new()
    {
        SourceId = from, TargetId = to, Kind = EdgeKind.Modeled, ColorHex = "#0000FF",
        Metadata = reversed is null ? new() : new Dictionary<string, object?> { ["FlowReversed"] = reversed },
    };

    /// <summary>Two chillers and two pumps in parallel feeding two loads, with a return main.</summary>
    private static SystemGraph Loop() => new()
    {
        SystemTypeName = "CHW", Discipline = Discipline.Piping, RootNodeId = "ch1",
        Classifications = ["SupplyHydronic"],
        Nodes =
        [
            Node("ch1", NodeKind.Equipment, "Mechanical Equipment", "Chiller", NodeRole.HeatTransfer),
            Node("ch2", NodeKind.Equipment, "Mechanical Equipment", "Chiller", NodeRole.HeatTransfer),
            Tee("t1"), Tee("t2"), Tee("t3"), Tee("t4"), Tee("r1"), Tee("r2"),
            Node("p1", NodeKind.Equipment, "Mechanical Equipment", "Pump", NodeRole.Pump),
            Node("p2", NodeKind.Equipment, "Mechanical Equipment", "Pump", NodeRole.Pump),
            Valve("c1", "Check Valve"), Valve("c2", "Check Valve"),
            Valve("v1"), Valve("v2"), Valve("v3"), Valve("v4"),
            Node("a1", NodeKind.Equipment, "Mechanical Equipment", "AHU", NodeRole.Load),
            Node("a2", NodeKind.Equipment, "Mechanical Equipment", "AHU", NodeRole.Load),
        ],
        Edges =
        [
            Edge("ch1", "t1", false), Edge("ch2", "t1", false), Edge("t1", "t2", false),
            Edge("t2", "p1", false), Edge("t2", "p2", false), Edge("p1", "c1", false), Edge("p2", "c2", false),
            Edge("c1", "t3", false), Edge("c2", "t3", false), Edge("t3", "t4", false),
            Edge("t4", "v1", false), Edge("t4", "v2", false), Edge("v1", "a1", false), Edge("v2", "a2", false),
            Edge("ch1", "r1", true), Edge("ch2", "r1", true), Edge("r1", "r2", true),
            Edge("r2", "v3", true), Edge("r2", "v4", true), Edge("v3", "a1", true), Edge("v4", "a2", true),
        ],
    };

    private static SystemGraph Chain(params SysNode[] nodes) => new()
    {
        SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = nodes[0].Id, Nodes = nodes,
        Edges = nodes.Zip(nodes.Skip(1), (a, b) => Edge(a.Id, b.Id)).ToList(),
    };

    private static Graph Draw(SystemGraph system, DisciplineSettings settings)
    {
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        Assert.True(SymbolComposer.Attach(graph, system, settings));
        SchematicLayoutEngine.Layout(graph, (text, size) =>
            (text.Split('\n').Max(l => l.Length) * size * 0.55, text.Split('\n').Length * size * 1.2));
        return graph;
    }

    /// <summary>The full line from connection point to connection point, arrowheads included.</summary>
    private static List<Point> Line(Edge edge)
    {
        var geometry = edge.GeometryEdge.EdgeGeometry;
        var curve = (Curve)geometry.Curve;
        return
        [
            geometry.SourceArrowhead?.TipPosition ?? curve.Start,
            .. curve.Segments.Skip(1).Select(s => s.Start),
            geometry.TargetArrowhead?.TipPosition ?? curve.End,
        ];
    }

    /// <summary>A glyph's connection points in geometry coordinates.</summary>
    private static IEnumerable<Point> Ports(Node node)
    {
        var placement = SymbolPlacement.Of(node)!;
        foreach (var port in placement.Glyph!.Ports)
        {
            double x = port.X, y = port.Y;
            for (var i = 0; i < placement.QuarterTurns; i++)
                (x, y) = (-y, x);
            yield return node.GeometryNode.Center + new Point(x, -y);
        }
    }

    /// <summary>
    /// The straight part of a tee is its real straight run, also when it is fed through its branch
    /// and also when the layout puts the neighbours elsewhere.
    /// </summary>
    [Theory]
    [InlineData("in", "a")]
    [InlineData("in", "b")]
    [InlineData("a", "b")]
    public void Tee_KeepsItsStraightRunStraight(string first, string second)
    {
        string[] ends = ["in", "a", "b"];
        var branch = ends.Single(e => e != first && e != second);
        Vector3 Normal(string id) => id == first ? new(1, 0, 0) : id == second ? new(-1, 0, 0) : new(0, 1, 0);
        SysEdge Join(string id, bool fromTee)
        {
            var end = new EdgeEndpoint { ConnectorId = Array.IndexOf(ends, id), WorldNormal = Normal(id) };
            return fromTee ? Edge("t", id) with { SourceEnd = end } : Edge(id, "t") with { TargetEnd = end };
        }

        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "in",
            Nodes = [Valve("in"), Tee("t"), Valve("a"), Valve("b")],
            Edges = [Join("in", false), Join("a", true), Join("b", true)],
        };
        var graph = Draw(system, TopDown);
        var stem = Ports(graph.FindNode("t")).Last();
        foreach (var edge in graph.Edges)
        {
            var other = edge.Source == "t" ? edge.Target : edge.Source;
            var end = edge.Source == "t" ? Line(edge)[0] : Line(edge)[^1];
            Assert.Equal(other == branch, (end - stem).Length < 0.5);
        }
    }

    /// <summary>A tap has the direction of the pipe it is cut into, so only its connector tells it from the run.</summary>
    [Fact]
    public void Tap_LeavesTheRunStraight_WhenFedThroughTheTap()
    {
        SysNode Pipe(string id, long element) => Node(id, NodeKind.Junction, "Pipes", "Pipe") with
        {
            ElementId = element,
            Metadata = new Dictionary<string, object?> { ["TapIndex"] = 0, [DuctTreeLayout.TapConnectorKey] = 7 },
        };
        EdgeEndpoint End(int id, double x) => new() { ConnectorId = id, WorldNormal = new Vector3(x, 0, 0) };
        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "in",
            Nodes = [Valve("in"), Pipe("t", 500), Valve("a"), Valve("b")],
            Edges =
            [
                Edge("in", "t") with { TargetEnd = End(7, 1) },
                Edge("t", "a") with { SourceEnd = End(0, -1) },
                Edge("t", "b") with { SourceEnd = End(1, 1) },
            ],
        };
        var graph = Draw(system, TopDown);
        var center = graph.FindNode("t").GeometryNode.Center;
        var run = graph.Edges.Where(e => e.Source == "t").Select(e => Line(e)[0] - center).ToList();
        Assert.True((run[0] + run[1]).Length < 0.5, $"{run[0]} and {run[1]} are not opposite");
    }

    public static TheoryData<bool, SnapMode> Layouts => new()
    {
        { true, SnapMode.ConnectionPoints }, { false, SnapMode.ConnectionPoints },
        { true, SnapMode.SideCenters }, { true, SnapMode.AnywhereOnSide },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void Lines_AreOrthogonal_StartAndEndOnTheComponent_AndCrossNoComponent(bool processLoop, SnapMode snap)
    {
        var graph = Draw(Loop(), new DisciplineSettings { AutoProcessLayout = processLoop, RiserLayout = false, Snap = snap });

        foreach (var edge in graph.Edges)
        {
            var line = Line(edge);
            for (var i = 1; i < line.Count; i++)
            {
                var leg = line[i] - line[i - 1];
                Assert.True(Math.Abs(leg.X) < 0.01 || Math.Abs(leg.Y) < 0.01, $"{edge.Source}>{edge.Target} slants");

                var box = new Rectangle(line[i], line[i - 1]);
                foreach (var node in graph.Nodes)
                {
                    var inside = node.GeometryNode.BoundingBox;
                    inside.Pad(-1);
                    Assert.False(inside.Intersects(box), $"{edge.Source}>{edge.Target} crosses {node.Id}");
                }
            }

            Assert.True(OnBorder(edge.SourceNode, line[0]));
            Assert.True(OnBorder(edge.TargetNode, line[^1]));
        }
    }

    private static bool OnBorder(Node node, Point p)
    {
        var box = node.GeometryNode.BoundingBox;
        var outer = box;
        outer.Pad(0.01);
        var inner = box;
        inner.Pad(-0.01);
        return outer.Contains(p) && !inner.Contains(p);
    }

    [Fact]
    public void Lines_MeetFixedSymbolsAtTheirConnectionPoints_OnePerLine()
    {
        var graph = Draw(Loop(), new DisciplineSettings { RiserLayout = false });

        foreach (var node in graph.Nodes.Where(n => SymbolPlacement.Of(n)!.Glyph!.Ports.Count > 0))
        {
            var ports = Ports(node).ToList();
            var ends = node.OutEdges.Select(e => Line(e)[0]).Concat(node.InEdges.Select(e => Line(e)[^1])).ToList();
            var used = ends.Select(end => ports.FindIndex(p => (p - end).Length < 0.01)).ToList();
            Assert.DoesNotContain(-1, used);
            Assert.Equal(used.Count, used.Distinct().Count());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectionalSymbols_PointWithTheFlow(bool reversed)
    {
        var system = Chain(Valve("a"), Valve("check", "Check Valve"), Valve("b"));
        system = system with { Edges = [Edge("a", "check", reversed), Edge("check", "b", reversed)] };

        var graph = Draw(system, TopDown);

        // The first glyph port is the inlet.
        var inlet = Ports(graph.FindNode("check")).First();
        var fed = reversed ? Line(graph.Edges.Single(e => e.Target == "b"))[0] : Line(graph.Edges.Single(e => e.Source == "a"))[^1];
        Assert.True((inlet - fed).Length < 0.01);
    }

    [Fact]
    public void RunIn_IsStraightForAtLeastTheConfiguredLength_AndRulesOverrideIt()
    {
        var settings = TopDown with
        {
            RunInLength = 10,
            ComponentRules = [new ComponentRule { Match = "Chiller", RunIn = 25 }],
        };
        var graph = Draw(Loop(), settings);

        foreach (var edge in graph.Edges.Where(e => e.Source.StartsWith("ch", StringComparison.Ordinal)))
        {
            var line = Line(edge);
            Assert.True((line[1] - line[0]).Length >= 25 - 0.01, $"{edge.Source}>{edge.Target}");
        }
    }

    [Fact]
    public void StraightChain_IsDrawnWithoutJogs()
    {
        var graph = Draw(Chain(Valve("a"), Valve("b", "Ball Valve"), Valve("c", "Strainer"), Valve("d")), TopDown);
        Assert.All(graph.Edges, e => Assert.Equal(2, Line(e).Count));
    }

    [Fact]
    public void Reroute_AfterAMove_FollowsTheComponent_AndMovesNothingElse()
    {
        var graph = Draw(Loop(), new DisciplineSettings { RiserLayout = false });
        var others = graph.Nodes.Where(n => n.Id != "v1").ToDictionary(n => n.Id, n => n.GeometryNode.Center);
        var target = graph.FindNode("v1").GeometryNode.Center + new Point(0, 200);
        graph.FindNode("v1").GeometryNode.Center = target;

        SchematicLayoutEngine.Reroute(graph);

        Assert.True((graph.FindNode("v1").GeometryNode.Center - target).Length < 0.01);
        Assert.All(others, o => Assert.True((graph.FindNode(o.Key).GeometryNode.Center - o.Value).Length < 0.01));
        var end = Line(graph.Edges.Single(e => e.Target == "v1"))[^1];
        Assert.Contains(Ports(graph.FindNode("v1")), p => (p - end).Length < 0.01);
    }

    [Fact]
    public void ManyLines_FallBackToSimpleRoutes_ThatStillSnap()
    {
        var leaves = Enumerable.Range(0, SchematicLayoutEngine.ObstacleRoutingLimit + 1).Select(i => Valve($"v{i}")).ToList();
        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "root",
            Nodes = [Node("root", NodeKind.Equipment, "Mechanical Equipment", "Header"), .. leaves],
            Edges = leaves.Select(l => Edge("root", l.Id)).ToList(),
        };
        var graph = Draw(system, TopDown);
        Assert.All(graph.Edges, e => Assert.Contains(Ports(e.TargetNode), p => (p - Line(e)[^1]).Length < 0.01));
    }

    [Theory]
    [InlineData("Transition", 1)]
    [InlineData("Transition", 2)]
    [InlineData("TapAdjustable", 1)]
    [InlineData("TapAdjustable", 2)]
    public void TaperedFittings_PutTheirWideEndOnTheRightLine(string part, int wide)
    {
        SysNode Duct(string id) => Node(id, NodeKind.Segment, "Ducts", "Duct");
        var fitting = Node("f", NodeKind.InlineComponent, "Duct Fittings", "F") with
        {
            Metadata = new Dictionary<string, object?>
            {
                [SymbolResolver.PartTypeKey] = part, [SymbolResolver.WideConnectorKey] = wide,
            },
        };
        var system = Chain(Duct("a"), fitting, Duct("b")) with
        {
            Discipline = Discipline.Duct,
            Edges =
            [
                Edge("a", "f", false) with { TargetEnd = new EdgeEndpoint { ConnectorId = 1 } },
                Edge("f", "b", false) with { SourceEnd = new EdgeEndpoint { ConnectorId = 2 } },
            ],
        };
        var graph = Draw(system, TopDown);

        var placement = SymbolPlacement.Of(graph.FindNode("f"))!;
        var port = placement.Glyph!.Ports.Single(p => p.Wide == true);
        var (x, y) = placement.Rotated(port.X, port.Y);
        var neighbour = graph.FindNode(wide == 1 ? "a" : "b").GeometryNode.Center - graph.FindNode("f").GeometryNode.Center;
        Assert.True(x * neighbour.X - y * neighbour.Y > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Takeoff_SlopesTowardsTheAirOfTheMain(bool returnAir)
    {
        SysNode Duct(string id) => Node(id, NodeKind.Segment, "Ducts", "Duct");
        var tap = Node("tap", NodeKind.Junction, "Ducts", "Duct") with
        {
            Metadata = new Dictionary<string, object?> { ["TapIndex"] = 0 },
        };
        var takeoff = Node("f", NodeKind.InlineComponent, "Duct Fittings", "F") with
        {
            Metadata = new Dictionary<string, object?>
            {
                [SymbolResolver.PartTypeKey] = "TapAdjustable", [SymbolResolver.WideConnectorKey] = 1,
            },
        };
        var system = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Duct, RootNodeId = "a",
            Nodes = [Duct("a"), tap, Duct("b"), takeoff, Duct("c")],
            Edges =
            [
                Edge("a", "tap", returnAir), Edge("tap", "b", returnAir),
                Edge("tap", "f", returnAir) with { TargetEnd = new EdgeEndpoint { ConnectorId = 1 } },
                Edge("f", "c", returnAir) with { SourceEnd = new EdgeEndpoint { ConnectorId = 2 } },
            ],
        };
        var graph = Draw(system, TopDown);
        // The main runs left to right with the branch below it.
        void Place(string id, double x, double y) => graph.FindNode(id).GeometryNode.Center = new Point(x, y);
        Place("a", 0, 0); Place("tap", 100, 0); Place("b", 200, 0); Place("f", 100, -100); Place("c", 100, -200);
        SchematicLayoutEngine.Reroute(graph);

        var placement = SymbolPlacement.Of(graph.FindNode("f"))!;
        // The boot's far corner is the one at the end of the slope.
        var tip = placement.Glyph!.Paths[0].Data.Split(' ');
        var (x, y) = placement.Rotated(double.Parse(tip[1]), double.Parse(tip[2]));
        Assert.True(y < 0, "the wide end faces the main");
        // Air reaches a supply branch, and leaves a return branch, on the side of the air handler.
        Assert.True(x < 0, "the slope lies towards the air handler");
    }

    [Fact]
    public void SymbolsOff_LeavesTheGraphUntouched()
    {
        var settings = new DisciplineSettings { UseComponentSymbols = false };
        var graph = MsaglGraphAdapter.ToDrawingGraph(Loop(), settings);
        Assert.False(SymbolComposer.Attach(graph, Loop(), settings));
        Assert.All(graph.Nodes, n => Assert.Null(SymbolPlacement.Of(n)));
    }

    [Fact]
    public void Separator_MovesALineOffAnother_ButLeavesSharedEndsTogether()
    {
        List<Point> a = [new(0, 0), new(50, 0), new(50, 100), new(100, 100)];
        List<Point> b = [new(0, 40), new(50, 40), new(50, 140), new(100, 140)];
        List<List<Point>> routes = [[.. a], [.. b]];
        LineSeparator.Separate(routes, [(10, 10), (10, 10)], []);
        Assert.True(Math.Abs(routes[0][1].X - routes[1][1].X) >= 5.9);

        List<List<Point>> shared = [[.. a], [a[0], new(50, 0), new(50, 60), new(100, 60)]];
        LineSeparator.Separate(shared, [(10, 10), (10, 10)], []);
        Assert.Equal(a, shared[0]);
    }

    [Fact]
    public void Svg_ContainsEverySymbolAndEscapesLabels()
    {
        var settings = TopDown with
        {
            CategoryOverrides = new() { ["Pipe Accessories"] = new CategorySymbolConfig { LabelFormat = "[Name]" } },
        };
        var graph = Draw(Chain(Valve("a", "Valve <1 & 2>"), Valve("b")), settings);
        var svg = SymbolSvg.Render(graph);
        Assert.Equal(2, svg.Split("<g transform=\"translate").Length - 1);
        Assert.Contains("Valve &lt;1 &amp; 2&gt;", svg);
        System.Xml.Linq.XElement.Parse($"<svg>{svg}</svg>");
    }

    /// <summary>A ring of pipe hanging on one tee, which the compact layout folds into a line from the tee to itself.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RingOnOneTee_IsDrawnAsLoopsThatTouchOnlyTheTee(int rings)
    {
        var chain = Chain(Node("p", NodeKind.Equipment, "Mechanical Equipment", "Pump", NodeRole.Pump), Tee("t"), Valve("v"));
        var system = chain with
        {
            Edges = [.. chain.Edges, .. Enumerable.Range(0, rings).Select(_ => Edge("t", "t"))],
        };

        var graph = Draw(system, TopDown);

        var tee = graph.FindNode("t");
        var box = tee.GeometryNode.BoundingBox;
        var loops = tee.SelfEdges.Select(e => e.GeometryEdge.Curve).ToList();
        Assert.Equal(rings, loops.Count);
        Assert.Equal(rings, loops.Select(c => c.BoundingBox.Right).Distinct().Count());
        foreach (var loop in loops)
        {
            Assert.True(double.IsFinite(loop.BoundingBox.Width) && loop.BoundingBox.Width > 0 && loop.BoundingBox.Height > 0);
            Assert.True(loop.BoundingBox.Right > box.Right && loop.BoundingBox.Top > box.Top);
            Assert.True(graph.GeometryGraph.BoundingBox.Contains(loop.BoundingBox));
            Assert.DoesNotContain(graph.Nodes, n => n != tee && n.GeometryNode.BoundingBox.Intersects(loop.BoundingBox));
        }

        tee.GeometryNode.Center += new Point(30, 10);
        SchematicLayoutEngine.Reroute(graph);
        Assert.All(tee.SelfEdges, e => Assert.True(e.GeometryEdge.Curve.BoundingBox.Right > tee.GeometryNode.BoundingBox.Right));
    }

    /// <summary>A run-in longer than the gap it crosses: the line used to go up 14 and come back 6, so
    /// one spot on it read as two different places on the pipe.</summary>
    [Fact]
    public void ALine_NeverDoublesBackOnItself()
    {
        var route = SchematicLayoutEngine.Simplify([new(0, 0), new(0, 14), new(0, 8), new(50, 8), new(64, 8), new(60, 8)]);

        Assert.Equal([new(0, 0), new(0, 8), new(60, 8)], route);
        Assert.Equal([new Microsoft.Msagl.Core.Geometry.Point(0, 0)], SchematicLayoutEngine.Simplify([new(0, 0), new(0, 14), new(0, 0)]));
    }
}
