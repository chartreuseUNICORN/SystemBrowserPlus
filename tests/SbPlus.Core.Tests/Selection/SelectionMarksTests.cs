using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Selection;
using Xunit;

namespace SbPlus.Core.Tests.Selection;

public class SelectionMarksTests
{
    private const long Trunk = 10, Elbow = 11, Takeoff = 12, Box = 13, Pipe = 14, Circuit = 99;

    private static SysNode Node(string id, long element, NodeKind kind, int? tap = null) => new()
    {
        Id = id, ElementId = element, Kind = kind,
        Metadata = tap is null
            ? new Dictionary<string, object?>()
            : new Dictionary<string, object?> { ["TapIndex"] = 0, [DuctTreeLayout.TapConnectorKey] = tap },
    };

    private static SysEdge Edge(string from, string to, int? fromConnector = null) => new()
    {
        SourceId = from, TargetId = to, Kind = EdgeKind.Modeled,
        SourceEnd = fromConnector is { } id ? new EdgeEndpoint { ConnectorId = id } : null,
    };

    private static SystemGraph Graph(SysNode[] nodes, params SysEdge[] edges) => new()
    {
        SystemTypeName = "T", Discipline = Discipline.Duct, RootNodeId = nodes[0].Id,
        Nodes = nodes, Edges = edges,
    };

    // A duct tapped twice: its end 1 meets an elbow, its taps 5 and 6 feed a takeoff and a box.
    private static SystemGraph TappedDuct() => Graph(
        [
            Node("elbow", Elbow, NodeKind.InlineComponent),
            Node("t0", Trunk, NodeKind.Junction, tap: 5), Node("t1", Trunk, NodeKind.Junction, tap: 6),
            Node("takeoff", Takeoff, NodeKind.InlineComponent), Node("box", Box, NodeKind.Equipment),
        ],
        Edge("t0", "elbow", 1), Edge("t0", "t1", 5), Edge("t0", "takeoff", 5), Edge("t1", "box", 6));

    [Fact]
    public void TappedDuct_IsMarkedAlongItsLines_NotAsBoxesOnItsTaps()
    {
        var marks = SelectionMarks.Find(TappedDuct(), [Trunk])!;

        Assert.Empty(marks.Components);
        Assert.Equal(["t0", "t1"], marks.RunPoints.Order());
        Assert.True(marks.HasLine("elbow", "t0"));
        Assert.True(marks.HasLine("t1", "t0"));
        Assert.False(marks.HasLine("t0", "takeoff"));
        Assert.False(marks.HasLine("t1", "box"));
    }

    [Fact]
    public void Component_IsMarkedItself_WithoutItsLines()
    {
        var marks = SelectionMarks.Find(TappedDuct(), [Box])!;

        Assert.Equal(["box"], marks.Components);
        Assert.Empty(marks.Lines);
    }

    [Fact]
    public void FoldedPipe_MarksItsLine()
    {
        var folded = Edge("a", "b") with
        {
            InlineComponents = [new InlineComponent { Id = "p", ElementId = Pipe, Kind = NodeKind.Segment, T = 0.5 }],
        };
        var marks = SelectionMarks.Find(Graph([Node("a", 1, NodeKind.Equipment), Node("b", 2, NodeKind.Equipment)], folded), [Pipe])!;

        Assert.True(marks.HasLine("b", "a"));
        Assert.Empty(marks.Components);
    }

    [Fact]
    public void PipeWithItsOwnNode_MarksTheLinesOnBothSides()
    {
        var graph = Graph(
            [Node("a", 1, NodeKind.Equipment), Node("p", Pipe, NodeKind.Segment), Node("b", 2, NodeKind.Equipment)],
            Edge("a", "p"), Edge("p", "b"));
        var marks = SelectionMarks.Find(graph, [Pipe])!;

        Assert.Equal(["p"], marks.RunPoints);
        Assert.Equal(2, marks.Lines.Count);
        Assert.Empty(marks.Components);
    }

    [Fact]
    public void Circuit_MarksItsLine()
    {
        var feeder = Edge("a", "b") with { Metadata = new Dictionary<string, object?> { ["CircuitId"] = Circuit } };
        var marks = SelectionMarks.Find(Graph([Node("a", 1, NodeKind.Panel), Node("b", 2, NodeKind.Panel)], feeder), [Circuit])!;

        Assert.True(marks.HasLine("a", "b"));
        Assert.Empty(marks.Components);
    }

    [Fact]
    public void NothingOnTheDrawing_IsNull()
    {
        Assert.Null(SelectionMarks.Find(TappedDuct(), []));
        Assert.Null(SelectionMarks.Find(TappedDuct(), [12345]));
    }
}
