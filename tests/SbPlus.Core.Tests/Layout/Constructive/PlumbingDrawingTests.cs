using System.Text;
using System.Xml.Linq;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Riser;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>The plumbing riser as the pane draws it: adapter, symbols, engine and SVG together.</summary>
public class PlumbingDrawingTests
{
    public static TheoryData<string> Archetypes => ["one riser", "tees on the riser", "two risers", "missing levels"];

    private static SystemGraph System(string name) => name switch
    {
        "one riser" => PlumbingArchetypes.OneRiserThreeLevels(),
        "tees on the riser" => PlumbingArchetypes.TeesOnTheRiser(),
        "two risers" => PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo(),
        _ => PlumbingArchetypes.OneRiserWithMissingLevels(),
    };

    private static Point At(Graph graph, string id) => graph.FindNode(id).GeometryNode.Center;

    internal static void AssertDrawn(Graph graph)
    {
        var nodes = graph.Nodes.ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var other in nodes.Skip(i + 1))
                Assert.False(nodes[i].GeometryNode.BoundingBox.Intersects(other.GeometryNode.BoundingBox), $"{nodes[i].Id} overlaps {other.Id}");
        }

        Assert.All(graph.Edges, e =>
        {
            Assert.NotNull(e.GeometryEdge.Curve);
            AssertTouches(e.SourceNode, e.GeometryEdge.Curve.Start);
            AssertTouches(e.TargetNode, e.GeometryEdge.Curve.End);
        });
    }

    private static void AssertTouches(Node node, Point end)
    {
        var box = node.GeometryNode.BoundingBox;
        box.Pad(0.5);
        Assert.True(box.Contains(end), $"a line misses {node.Id}");
    }

    [Theory]
    [MemberData(nameof(Archetypes))]
    public void EveryComponentStandsOnItsFloor(string name)
    {
        var system = System(name);
        var graph = PlumbingArchetypes.Draw(system);
        var floors = ConstructivePlan.Of(graph)!.Floors;

        AssertDrawn(graph);
        Assert.Equal(system.Levels.Select(l => l.Name), floors.Select(f => f.Name));
        foreach (var node in System(name == "missing levels" ? "one riser" : name).Nodes)
        {
            var box = graph.FindNode(node.Id).GeometryNode.BoundingBox;
            var level = floors.ToList().FindIndex(f => f.Name == (string)node.Metadata[PipeData.Level]!);
            Assert.True(box.Bottom > floors[level].Y, $"{node.Id} is below its floor");
            if (level + 1 < floors.Count)
                Assert.True(box.Top < floors[level + 1].Y, $"{node.Id} reaches the next floor");
        }
    }

    [Fact]
    public void ARiserIsOneStraightLine()
    {
        var graph = PlumbingArchetypes.Draw(PlumbingArchetypes.TeesOnTheRiser());

        var riser = graph.Edges.Where(e => e.Source.StartsWith('T') && e.Target.StartsWith('T')).ToList();
        Assert.Equal(3, riser.Count);
        Assert.All(riser, e => Assert.Equal(0, e.GeometryEdge.Curve.BoundingBox.Width, 3));
    }

    [Fact]
    public void FloorLines_SpanTheDrawing_WithTheirNamesClearOfIt()
    {
        var graph = PlumbingArchetypes.Draw(PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo());
        AssertFloorsSpan(graph);
    }

    private static void AssertFloorsSpan(Graph graph)
    {
        var bounds = graph.GeometryGraph.BoundingBox;
        var left = graph.Nodes.Min(n => n.GeometryNode.BoundingBox.Left);
        var right = graph.Nodes.Max(n => n.GeometryNode.BoundingBox.Right);
        Assert.All(ConstructivePlan.Of(graph)!.Floors, f =>
        {
            Assert.True(f.Left + Plant.Measure(f.Name, RiserDiagram.FloorTextHeight).Item1 < left);
            Assert.True(f.Right > right);
            Assert.True(bounds.Contains(new Point(f.Left, f.Y)) && bounds.Contains(new Point(f.Right, f.Y)));
        });
    }

    [Fact]
    public void ADraggedComponent_StaysWhereItWasDropped_AndTheFloorsFollow()
    {
        var graph = PlumbingArchetypes.Draw(PlumbingArchetypes.OneRiserThreeLevels());
        var floors = ConstructivePlan.Of(graph)!.Floors;
        var others = graph.Nodes.Where(n => n.Id != "F3b").ToDictionary(n => n.Id, n => n.GeometryNode.Center);
        var home = At(graph, "F3b");
        var dropped = new Point(floors[0].Right + 400, home.Y + 35);
        graph.FindNode("F3b").GeometryNode.Center = dropped;

        SchematicLayoutEngine.Reroute(graph);

        Assert.Equal(dropped, At(graph, "F3b"));
        Assert.All(others, o => Assert.Equal(o.Value, At(graph, o.Key)));
        AssertDrawn(graph);
        AssertFloorsSpan(graph);
        var moved = ConstructivePlan.Of(graph)!.Floors;
        Assert.Equal(floors.Select(f => (f.Name, f.Y)), moved.Select(f => (f.Name, f.Y)));
        Assert.True(moved[0].Right > floors[0].Right + 300);

        graph.FindNode("F3b").GeometryNode.Center = home;
        SchematicLayoutEngine.Reroute(graph);
        Assert.Equal(floors, ConstructivePlan.Of(graph)!.Floors);
    }

    [Fact]
    public void Svg_HasTheFloorsBehindTheDrawing()
    {
        var graph = PlumbingArchetypes.Draw(PlumbingArchetypes.OneRiserThreeLevels());
        using var stream = new MemoryStream();
        new SvgGraphWriter(stream, graph).Write();
        var plain = Encoding.UTF8.GetString(stream.ToArray());

        var svg = RiserSvg.InsertBehind(plain, graph);

        var root = XDocument.Parse(svg.TrimStart('\uFEFF')).Root!;
        Assert.Equal(["Level 1", "Level 2", "Level 3"],
            root.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).Where(v => v.StartsWith("Level ")));
        var floor = ConstructivePlan.Of(graph)!.Floors[0];
        Assert.True((double)root.Attribute("width")! > floor.Right - floor.Left);
        Assert.InRange(svg.IndexOf(RiserSvg.FloorColor, StringComparison.Ordinal), 0, svg.IndexOf("<path", StringComparison.Ordinal) + 200);
    }

    [Fact]
    public void Svg_WithoutFloors_IsLeftAlone()
    {
        var graph = PlumbingArchetypes.Draw(
            PlumbingArchetypes.OneRiserThreeLevels(), new DisciplineSettings { RiserLayout = false });

        Assert.Null(ConstructivePlan.Of(graph));
        Assert.Equal("<svg><g /></svg>", RiserSvg.InsertBehind("<svg><g /></svg>", graph));
    }

    [Fact]
    public void AHydronicGraphWithLevels_StillGetsTheHydronicDrawing()
    {
        var system = Plant.OneLoop().Build();
        system = system with
        {
            Classifications = [.. system.Classifications, PlumbingArchetypes.ColdWater],
            Levels = [PlumbingArchetypes.Level(0), PlumbingArchetypes.Level(1)],
            Nodes = [.. system.Nodes.Select(n => n with
            {
                Metadata = new Dictionary<string, object?>((IDictionary<string, object?>)n.Metadata) { [PipeData.LevelElevation] = 0.0 },
            })],
        };

        var graph = MsaglGraphAdapter.ToDrawingGraph(system, new DisciplineSettings());

        Assert.NotNull(RiserDiagram.Of(graph));
        Assert.Null(ConstructivePlan.Of(graph));
    }

    /// <summary>A system of tees, crosses, valves and fixtures on up to five floors, some of it apart from the rest or without a level.</summary>
    internal static SystemGraph Any(int seed, bool loops)
    {
        var random = new Random(seed);
        var floors = 2 + random.Next(4);
        var b = new SystemGraphBuilder().SetSystemType("Any", Discipline.Piping).AddSystemId(1)
            .AddClassification(random.Next(2) == 0 ? PlumbingArchetypes.Sanitary : PlumbingArchetypes.ColdWater);
        for (var i = 0; i < floors; i++) b.AddLevel(PlumbingArchetypes.Level(i));

        b.AddNode("N0", 1000, NodeKind.Junction, "Tee", "Pipe Fittings", PlumbingArchetypes.On(0)).SetRootNodeId("N0");
        var joints = new List<(string Id, int Level, int Lines)> { ("N0", 0, 0) };
        for (var i = 1; i < 60 + random.Next(100); i++)
        {
            var at = random.Next(joints.Count);
            var joint = joints[at];
            if (joint.Lines >= 4) continue;
            joints[at] = joint with { Lines = joint.Lines + 1 };
            var level = random.Next(4) == 0 ? Math.Min(Math.Max(joint.Level + random.Next(-1, 3), 0), floors - 1) : joint.Level;
            var (kind, name, category) = random.Next(7) switch
            {
                0 => (NodeKind.Equipment, "Lavatory with a long name", "Plumbing Fixtures"),
                1 => (NodeKind.Equipment, "WC", "Plumbing Fixtures"),
                2 => (NodeKind.InlineComponent, "Gate valve", "Pipe Accessories"),
                _ => (NodeKind.Junction, "Tee", "Pipe Fittings"),
            };
            var metadata = random.Next(8) == 0 ? new Dictionary<string, object?>() : PlumbingArchetypes.On(level);
            if (kind == NodeKind.Junction) (metadata["PartType"], metadata["Family"]) = ("Tee", "PVC - DWV");
            // Some parts stand alone, and may know no level.
            var isApart = random.Next(12) == 0;
            if (isApart && random.Next(2) == 0) metadata.Clear();
            b.AddNode($"N{i}", 1000 + i, kind, name, category, metadata);
            if (!isApart) b.AddEdge(joint.Id, $"N{i}", EdgeKind.Modeled);
            if (kind != NodeKind.Equipment) joints.Add(($"N{i}", level, kind == NodeKind.Junction ? 1 : 2));
            if (loops && random.Next(8) == 0) b.AddEdge(joints[random.Next(joints.Count)].Id, $"N{i}", EdgeKind.Modeled);
        }

        return b.Build();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnySystem_IsDrawnWithoutOverlaps_WhateverItsOrder(bool loops)
    {
        int bent = 0, lines = 0;
        for (var seed = 0; seed < 150; seed++)
        {
            var system = Any(seed, loops);
            // With few levels known it is not drawn by floor.
            if (LayoutSelector.Resolve(system, new DisciplineSettings()) != LayoutDirection.PlumbingRiser) continue;
            var graph = PlumbingArchetypes.Draw(system);
            Assert.Equal(system.Nodes.Count, graph.NodeCount);
            AssertDrawn(graph);
            foreach (var e in graph.Edges)
            {
                lines++;
                var box = e.GeometryEdge.Curve.BoundingBox;
                if (Math.Min(box.Width, box.Height) > 0.01) bent++;
                else if (!loops)
                    Assert.All(graph.Nodes.Where(n => n != e.SourceNode && n != e.TargetNode),
                        n => Assert.False(n.GeometryNode.BoundingBox.Intersects(box), $"seed {seed}: {e.Source}-{e.Target} runs through {n.Id}"));
            }

            var reversed = PlumbingArchetypes.Draw(PlumbingArchetypes.Reversed(system));
            Assert.All(system.Nodes, n => Assert.True((At(graph, n.Id) - At(reversed, n.Id)).Length < 0.01, $"seed {seed}: {n.Id}"));
        }

        // A line bends where a pipe turns up or down in line with the one before it, and at the fourth line of a component.
        if (!loops) Assert.True(bent < 0.3 * lines, $"{bent} of {lines} lines bend");
    }

    /// <summary>The larger side of the system is on the branch here, so only the connectors tell what is straight.</summary>
    [Fact]
    public void ATee_GoesStraightOnThroughItsOppositeConnectors()
    {
        static EdgeEndpoint Facing(double x, double y) => new() { ConnectorId = 0, WorldNormal = new Vector3(x, y, 0) };
        var system = PlumbingArchetypes.OneRiserThreeLevels();
        var b = new SystemGraphBuilder().SetSystemType("Sanitary", Discipline.Piping).AddClassification(PlumbingArchetypes.Sanitary)
            .AddLevel(system.Levels[0]).AddLevel(system.Levels[1]).SetRootNodeId("Out");
        foreach (var (id, i) in new[] { "Out", "Tee", "End", "Off", "FA", "FB" }.Select((id, i) => (id, i)))
            b.AddNode(id, i + 1, id is "Tee" or "Off" ? NodeKind.Junction : NodeKind.Equipment, id, "Plumbing", PlumbingArchetypes.On(0));
        foreach (var (from, to) in new[] { ("Out", "Tee"), ("Tee", "End"), ("Tee", "Off"), ("Off", "FA"), ("Off", "FB") })
            b.AddEdge(from, to, EdgeKind.Modeled);
        var graph = b.Build();
        graph = graph with
        {
            Edges = [.. graph.Edges.Select(e => (e.SourceId, e.TargetId) switch
            {
                (_, "Tee") => e with { TargetEnd = Facing(-1, 0) },
                (_, "End") => e with { SourceEnd = Facing(1, 0) },
                (_, "Off") => e with { SourceEnd = Facing(0, 1) },
                _ => e,
            })],
        };

        var drawn = PlumbingArchetypes.Draw(graph);

        Assert.Equal(At(drawn, "Out").Y, At(drawn, "Tee").Y, 2);
        Assert.Equal(At(drawn, "Tee").Y, At(drawn, "End").Y, 2);
        Assert.Equal(At(drawn, "Tee").X, At(drawn, "Off").X, 2);
        Assert.NotEqual(At(drawn, "Tee").Y, At(drawn, "Off").Y, 2);
    }

    /// <summary>Every branch hangs on the one before it, which would nest one call for each.</summary>
    [Fact]
    public void BranchesOnBranches_DoNotExhaustTheStack()
    {
        var b = new SystemGraphBuilder().SetSystemType("Deep", Discipline.Piping).AddClassification(PlumbingArchetypes.Sanitary)
            .AddLevel(PlumbingArchetypes.Level(0)).AddLevel(PlumbingArchetypes.Level(1)).SetRootNodeId("N0");
        const int count = 5000;
        for (var i = 0; i < count; i++)
        {
            b.AddNode($"N{i}", 1000 + i, NodeKind.Junction, "Tee", "Pipe Fittings", PlumbingArchetypes.On(i % 2));
            if (i > 0) b.AddEdge($"N{i - 1}", $"N{i}", EdgeKind.Modeled);
        }

        var system = b.Build();
        var placed = new PlumbingRiserLayout().Place(system, system.Nodes.ToDictionary(n => n.Id, _ => (16.0, 16.0)));

        Assert.Equal(count, placed.Nodes.Select(n => (n.X, n.Y)).Distinct().Count());
    }
}
