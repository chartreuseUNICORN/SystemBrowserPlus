using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>The electrical one-line as the pane draws it: view, compactor, adapter, symbols and engine together.</summary>
public class OneLineDrawingTests
{
    private static readonly DisciplineSettings EveryCircuit =
        new() { OneLine = new OneLineSettings { Depth = LoadDepth.EveryCircuit } };

    private static CircuitRecord Circuit(long id, string number, params long[] elements) => new()
    {
        Id = id,
        ElementIds = elements,
        Metadata = new() { [OneLineView.CircuitIdKey] = id, ["CircuitNumber"] = number },
    };

    /// <summary>
    /// Board 1 feeds boards 2 and 3 among its own loads, given out of order; both feed board 4.
    /// Ids below 10 are boards or equipment.
    /// </summary>
    private static SystemGraph Distribution()
    {
        var circuits = new Dictionary<long, List<CircuitRecord>>
        {
            [1] =
            [
                Circuit(100, "10", 10), Circuit(101, "7,9,11", 3), Circuit(102, "2", 11), Circuit(103, "1,3,5", 2),
                Circuit(104, "4", 12), Circuit(105, "6", 13) with { Kind = CircuitKind.Spare, ElementIds = [] },
            ],
            [2] = [Circuit(110, "3", 20), Circuit(111, "1", 21), Circuit(112, "2", 22), Circuit(113, "5", 4)],
            [3] = [Circuit(120, "12", 30), Circuit(121, "2", 31), Circuit(122, "1", 4)],
            [4] = [Circuit(130, "2", 40), Circuit(131, "1", 41)],
        };
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, 1, circuits, id => id < 10
            ? new ElectricalElement(NodeKind.Equipment, $"Distribution Panel {id}", "Electrical Equipment")
            : new ElectricalElement(NodeKind.Terminal, $"Receptacle {id}", "Electrical Fixtures"));
        return builder.Build();
    }

    private static Graph Draw(SystemGraph system, DisciplineSettings settings)
    {
        var shown = OneLineView.Apply(system, settings.OneLine);
        if (settings.CompactLayout) shown = GraphCompactor.Compact(shown);
        return PlumbingArchetypes.Draw(shown, settings);
    }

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
            var route = e.GeometryEdge.EdgeGeometry;
            var curve = Assert.IsType<Curve>(route.Curve);
            Assert.All(curve.Segments.SelectMany(s => new[] { s.Start, s.End }),
                p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y), $"{e.Source} to {e.Target} is not finite"));
            AssertTouches(e.SourceNode, curve.Start);
            // The arrow points at what is fed, and its tip is the end of the line.
            AssertTouches(e.TargetNode, route.TargetArrowhead!.TipPosition);
        });
    }

    private static void AssertTouches(Node node, Point end)
    {
        var box = node.GeometryNode.BoundingBox;
        box.Pad(0.5);
        Assert.True(box.Contains(end), $"a line misses {node.Id}");
    }

    private static string[] LeftToRight(Graph graph, params string[] ids) =>
        [.. ids.OrderBy(id => At(graph, id).X)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CircuitsRunByNumber_BelowTheBoardThatFeedsThem(bool compact)
    {
        var system = Distribution();
        var graph = Draw(system, EveryCircuit with { CompactLayout = compact });

        Assert.IsType<OneLineLayout>(ConstructivePlan.Of(graph)!.Placer);
        AssertDrawn(graph);
        Assert.Equal(["elem_2", "elem_11", "elem_12", "circuit_105", "elem_3", "elem_10"],
            LeftToRight(graph, "elem_10", "elem_3", "elem_11", "elem_2", "elem_12", "circuit_105"));
        Assert.Equal(["elem_21", "elem_22", "elem_20", "elem_4"], LeftToRight(graph, "elem_4", "elem_20", "elem_21", "elem_22"));
        Assert.Equal(["elem_31", "elem_30"], LeftToRight(graph, "elem_30", "elem_31"));
        Assert.Equal(system.Edges.Count, graph.Edges.Count());
        Assert.All(system.Edges, e =>
            Assert.True(At(graph, e.SourceId).Y > At(graph, e.TargetId).Y, $"{e.SourceId} is not above {e.TargetId}"));
    }

    [Fact]
    public void AFullPanel_FeedsEveryCircuitFromAbove()
    {
        var circuits = Enumerable.Range(1, 42).Reverse().Select(n => Circuit(100 + n, $"{n}", 1000 + n)).ToList();
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, 1, new Dictionary<long, List<CircuitRecord>> { [1] = circuits },
            id => new ElectricalElement(NodeKind.Terminal, $"Receptacle {id}", "Electrical Fixtures"));

        var graph = Draw(builder.Build(), EveryCircuit);

        AssertDrawn(graph);
        Assert.Equal(Enumerable.Range(1, 42).Select(n => $"elem_{1000 + n}"),
            graph.Edges.OrderBy(e => At(graph, e.Target).X).Select(e => e.Target));
        // However far to the side a circuit is, its line leaves the bottom of the board
        // (a little inside the box where the corners are round).
        Assert.All(graph.Edges, e =>
        {
            Assert.Equal(e.SourceNode.GeometryNode.BoundingBox.Bottom, e.GeometryEdge.Curve.Start.Y, 0.5);
            Assert.Equal(e.TargetNode.GeometryNode.BoundingBox.Top, e.GeometryEdge.EdgeGeometry.TargetArrowhead!.TipPosition.Y, 0.5);
        });
    }

    [Fact]
    public void OddEvenOrder_ComesFromTheSettings()
    {
        var graph = Draw(Distribution(),
            EveryCircuit with { OneLine = EveryCircuit.OneLine with { SlotOrder = SlotOrder.OddEven } });

        AssertDrawn(graph);
        Assert.Equal(["elem_2", "elem_3", "elem_11", "elem_12", "circuit_105", "elem_10"],
            LeftToRight(graph, "elem_10", "elem_3", "elem_11", "elem_2", "elem_12", "circuit_105"));
    }

    [Theory]
    [InlineData(LoadDepth.StopAtPanels, SpareDisplay.Show)]
    [InlineData(LoadDepth.GroupLoads, SpareDisplay.Count)]
    public void ReducedViews_AreDrawnToo(LoadDepth depth, SpareDisplay spares)
    {
        var settings = new DisciplineSettings { OneLine = new OneLineSettings { Depth = depth, Spares = spares } };
        AssertDrawn(Draw(Distribution(), settings));
    }

    [Fact]
    public void Compacting_LeavesFeedsAndCircuitNumbersAlone()
    {
        // Electrical graphs have none of the pass-through nodes the compactor folds.
        var system = Distribution();
        Assert.Same(system, GraphCompactor.Compact(system));
    }

    [Fact]
    public void ADraggedBoard_StaysWhereItWasDropped_AndTheRestStaysPut()
    {
        var graph = Draw(Distribution(), EveryCircuit);
        var others = graph.Nodes.Where(n => n.Id != "elem_3").ToDictionary(n => n.Id, n => n.GeometryNode.Center);
        var dropped = At(graph, "elem_3") + new Point(900, 25);
        graph.FindNode("elem_3").GeometryNode.Center = dropped;

        SchematicLayoutEngine.Reroute(graph);

        Assert.Equal(dropped, At(graph, "elem_3"));
        Assert.All(others, o => Assert.Equal(o.Value, At(graph, o.Key)));
        AssertDrawn(graph);
    }

    [Fact]
    public void ThereAreNoFloorLines()
    {
        var graph = Draw(Distribution(), EveryCircuit);

        var plan = ConstructivePlan.Of(graph)!;
        Assert.Empty(plan.Floors);
        Assert.Equal(graph.GeometryGraph.BoundingBox, plan.Bounds);
        Assert.DoesNotContain(RiserSvg.FloorColor, RiserSvg.InsertBehind("<svg><g></g></svg>", graph));
    }
}
