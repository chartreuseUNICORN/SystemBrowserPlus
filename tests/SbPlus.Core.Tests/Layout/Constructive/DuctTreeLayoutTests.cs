using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

public class DuctTreeLayoutTests
{
    private static readonly DisciplineSettings Sideways = new() { Layout = LayoutDirection.SugiyamaTopToBottom };

    private static Point At(Graph graph, string id) => graph.FindNode(id).GeometryNode.Center;

    private static void AssertInLine(Graph graph, params string[] ids)
    {
        var points = ids.Select(id => At(graph, id)).ToList();
        var upright = Math.Abs(points[0].X - points[^1].X) < 0.01;
        for (var i = 1; i < points.Count; i++)
        {
            Assert.Equal(0, upright ? points[i].X - points[0].X : points[i].Y - points[0].Y, 2);
            // Always further on, never doubling back.
            var step = upright ? points[i].Y - points[i - 1].Y : points[i].X - points[i - 1].X;
            var whole = upright ? points[^1].Y - points[0].Y : points[^1].X - points[0].X;
            Assert.True(step * whole > 0, $"{ids[i]} is not after {ids[i - 1]}");
        }
    }

    private static void AssertClean(Graph graph)
    {
        var nodes = graph.Nodes.ToList();
        for (var i = 0; i < nodes.Count; i++)
            foreach (var other in nodes.Skip(i + 1))
                Assert.False(nodes[i].GeometryNode.BoundingBox.Intersects(other.GeometryNode.BoundingBox), $"{nodes[i].Id} overlaps {other.Id}");

        var boxes = graph.Edges.ToDictionary(e => e, e => e.GeometryEdge.Curve.BoundingBox);
        foreach (var (edge, box) in boxes)
        {
            Assert.True(Math.Min(box.Width, box.Height) < 0.01, $"{edge.Source}-{edge.Target} bends");
            foreach (var node in nodes.Where(n => n != edge.SourceNode && n != edge.TargetNode))
                Assert.False(node.GeometryNode.BoundingBox.Intersects(box), $"{edge.Source}-{edge.Target} runs through {node.Id}");
            foreach (var (other, otherBox) in boxes)
            {
                if (other == edge || new[] { other.Source, other.Target }.Intersect([edge.Source, edge.Target]).Any()) continue;
                Assert.False(box.Intersects(otherBox), $"{edge.Source}-{edge.Target} crosses {other.Source}-{other.Target}");
            }
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public void RealSupplySystem_KeepsStraightDuctInLine_UpToTheEndCap(bool sideways)
    {
        var graph = DuctFixtures.Draw(DuctFixtures.SupplyAir(), sideways ? Sideways : null);

        AssertInLine(graph, "E1023011", "1026642j0", "1026623j0", "1026571j0", "1026459j0", "1026398j0", "1026360j0", "1026321j0", "1023490j0", "C1023648");
        AssertInLine(graph, "1026571j0", "E1025651", "1025652j2", "1025652j1", "1025652j0", "C1025653");
        AssertInLine(graph, "1026642j0", "E1025773", "1045534j0", "1045534j1", "1045534j2", "1045534j3", "1025774j1", "1025774j0", "C1025775");
        AssertInLine(graph, "1045534j3", "1028113j0", "1028113j1", "1026781j0", "C1028081");
        AssertClean(graph);
    }

    [Fact]
    public void Branches_TurnOffSquare_ToTheSideTheyAreOnInPlan()
    {
        var graph = DuctFixtures.Draw(DuctFixtures.SupplyAir());

        // The trunk runs east and is drawn downwards, so north, on its left, is right on the drawing.
        Assert.Equal(At(graph, "1026571j0").Y, At(graph, "E1025651").Y, 2);
        Assert.True(At(graph, "E1025651").X > At(graph, "1026571j0").X);
        // That branch runs north with its diffusers east of it, on its right: down on the drawing.
        Assert.Equal(At(graph, "1025652j1").X, At(graph, "T1025649").X, 2);
        Assert.True(At(graph, "T1025649").Y < At(graph, "1025652j1").Y);
        // And one duct off it runs west, on its left.
        Assert.True(At(graph, "1028113j0").Y > At(graph, "1045534j3").Y);
    }

    [Fact]
    public void TheOrderOfNodesAndEdges_ChangesNothing()
    {
        var system = DuctFixtures.SupplyAir();
        var other = system with { Nodes = [.. system.Nodes.Reverse()], Edges = [.. system.Edges.Reverse()] };
        Graph a = DuctFixtures.Draw(system), b = DuctFixtures.Draw(other);
        Assert.All(system.Nodes, n => Assert.True((At(a, n.Id) - At(b, n.Id)).Length < 0.01, n.Id));
    }

    [Fact]
    public void AFittingTee_GoesStraightOnThroughItsOppositeConnectors()
    {
        // Comes in from the west; the terminal is straight on and the bigger part of the system turns north.
        var graph = DuctFixtures.Draw(DuctFixtures.Read("""
            E1|F2|0@0 0@1 0|0@10 0@-1 0
            F2|T3|1@11 0@1 0|0@20 0@0 0
            F2|F4|2@10 1@0 1|0@10 10@0 -1
            F4|T5|1@9 11@-1 0|0@0 11@0 0
            F4|T6|2@11 11@1 0|0@20 11@0 0
            """, "E1"));

        AssertInLine(graph, "E1", "F2", "T3");
        // The second tee is fed through its branch, so it splits both ways.
        AssertInLine(graph, "T5", "F4", "T6");
        AssertClean(graph);
    }

    [Fact]
    public void ADuctFedThroughATap_SplitsBothWays()
    {
        var graph = DuctFixtures.Draw(DuctFixtures.Read("""
            E1|2j0|0@0 0@0 1|2@0 10@1 0
            2j0|T3|0@-9 10@-1 0|0@-20 10@0 0
            2j0|C4|1@9 10@1 0|0@9 10@-1 0
            """, "E1"));

        AssertInLine(graph, "T3", "2j0", "C4");
        AssertInLine(graph, "E1", "2j0");
        Assert.True(At(graph, "T3").X > At(graph, "C4").X, "west is left of north, so right on a drawing that runs down");
    }

    [Fact]
    public void WithoutConnectors_TheTerminalIsTheBranch()
    {
        var system = DuctFixtures.SupplyAir();
        var graph = DuctFixtures.Draw(system with
        {
            Edges = [.. system.Edges.Select(e => e with { SourceEnd = null, TargetEnd = null })],
            Nodes = [.. system.Nodes.Select(n => n with { Metadata = new Dictionary<string, object?>() })],
        });

        AssertInLine(graph, "1025652j2", "1025652j1", "1025652j0", "C1025653");
        AssertClean(graph);
    }

    [Fact]
    public void AnyConnections_AreDrawn_WithoutOverlaps()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var lines = new List<string>();
            var ids = new List<string> { "E1" };
            for (var i = 2; i < 5 + random.Next(30); i++)
            {
                var id = random.Next(6) switch { 0 => $"T{i}", 1 => $"E{i}", 2 => $"C{i}", 3 => $"F{i}", _ => $"{i}j0" };
                string End() => $"{random.Next(4)}@{random.Next(50)} {random.Next(50)}@{random.Next(-1, 2)} {random.Next(-1, 2)}";
                // Some parts stand alone and some lines close a loop.
                if (random.Next(12) > 0) lines.Add($"{ids[random.Next(ids.Count)]}|{id}|{End()}|2@1 1@0 1");
                else lines.Add($"{id}|T{1000 + i}|2@1 1@0 1|{End()}");
                if (random.Next(10) == 0) lines.Add($"{ids[random.Next(ids.Count)]}|{id}|{End()}|2@2 2@0 1");
                ids.Add(id);
            }

            var nodes = DuctFixtures.Draw(DuctFixtures.Read(string.Join('\n', lines), ids[0])).Nodes.ToList();
            for (var i = 0; i < nodes.Count; i++)
                foreach (var other in nodes.Skip(i + 1))
                    Assert.False(nodes[i].GeometryNode.BoundingBox.Intersects(other.GeometryNode.BoundingBox), $"seed {seed}: {nodes[i].Id} overlaps {other.Id}");
        }
    }

    [Fact]
    public void TheSetting_BringsBackTheOrdinaryLayout()
    {
        var system = DuctFixtures.SupplyAir();
        Assert.Equal(LayoutDirection.DuctTree, LayoutSelector.Resolve(system, new DisciplineSettings()));
        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, LayoutSelector.Resolve(system, new DisciplineSettings { StraightDucts = false }));
        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, LayoutSelector.Resolve(system, new DisciplineSettings { UseComponentSymbols = false }));
    }

    /// <summary>The extractor cannot always find the connector of a tap. Its lines must not wind around the dot then.</summary>
    [Fact]
    public void UnknownTaps_StillGiveCleanCorners()
    {
        var system = DuctFixtures.SupplyAir();
        var graph = DuctFixtures.Draw(system with
        {
            Nodes = system.Nodes.Select(n => n with
            {
                Metadata = n.Metadata.ToDictionary(m => m.Key, m => m.Key == DuctTreeLayout.TapConnectorKey ? null : m.Value),
            }).ToList(),
        });

        AssertClean(graph);
        Assert.All(graph.Edges, e => Assert.InRange(((Curve)e.GeometryEdge.Curve).Segments.Count, 1, 2));
    }
}
