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

    private static void AssertDrawn(Graph graph)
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
        var dropped = home + new Point(400, 35);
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
}
