using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Editing;
using SbPlus.Core.Electrical;
using SbPlus.Core.Inspection;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;
using Point = Microsoft.Msagl.Core.Geometry.Point;

namespace SbPlus.Core.Tests.Inspection;

public class RunInspectionTests
{
    // 60 ft of 4", a reducer, 39 ft of 3".
    private static readonly RunReading Run = new(
        [
            Stretch(1, 60, "Pipe A", "100 GPM", "4\""),
            Stretch(2, 1, "Reducer", "100 GPM", null),
            Stretch(3, 39, "Pipe B", "100 GPM", "3\""),
        ], 4, "100 ft");

    [Theory]
    [InlineData(0, "Pipe A")]
    [InlineData(0.3, "Pipe A")]
    [InlineData(0.605, "Reducer")]
    [InlineData(0.61, "Pipe B")]
    [InlineData(1, "Pipe B")]
    public void ShowsTheElementAtThatShareOfTheRun(double fraction, string expected)
    {
        Assert.Equal(expected, RunInspection.Describe([(Run, new DropPoint.Fraction(fraction))])!.Title);
    }

    [Fact]
    public void ListsWhatChangesAlongTheRun_AndOnlyThat()
    {
        var data = RunInspection.Describe([(Run, new DropPoint.Fraction(0.3))])!;

        Assert.Equal(
            ["Flow: 100 GPM", "Size: 4\"", "Size along run: 4\" → 3\"", "Position: 30% of 100 ft"],
            data.Properties.Select(p => $"{p.Label}: {p.Value}"));
    }

    [Fact]
    public void LongListsOfChangesKeepTheirEnds()
    {
        var run = new RunReading(
            Enumerable.Range(1, 9).Select(i => Stretch(i, 10, "Duct", $"{i}00 CFM", null)).ToList(), 10, "90 ft");

        var data = RunInspection.Describe([(run, new DropPoint.Fraction(0.5))])!;

        Assert.Equal("100 CFM → 200 CFM → 300 CFM → … → 900 CFM",
            data.Properties.Single(p => p.Label == "Flow along run").Value);
    }

    [Fact]
    public void ParallelRuns_AreListedSideBySide()
    {
        var other = new RunReading([Stretch(1, 5, "Pipe C", null, null)], 2, "5 ft");

        var data = RunInspection.Describe([(Run, new DropPoint.Fraction(0.9)), (other, new DropPoint.Fraction(0.9))])!;

        Assert.Equal("2 parallel runs", data.Title);
        Assert.Equal(["100 GPM, 3\"", "not calculated"], data.Properties.Select(p => p.Value));
    }

    [Fact]
    public void ADirectConnectionHasFlowButNoPosition()
    {
        var joint = new RunReading([Stretch(0, 0, "Direct connection", "20 GPM", null)], 1, "0 ft");

        var data = RunInspection.Describe([(joint, new DropPoint.Fraction(0.7))])!;

        Assert.Equal("20 GPM", Assert.Single(data.Properties).Value);
    }

    [Fact]
    public void ARunWithNothingToRead_ShowsNothing() =>
        Assert.Null(RunInspection.Describe([(new RunReading([], 1, "0 ft"), new DropPoint.Fraction(0.5))]));

    [Fact]
    public void LinesOnTopOfEachOther_AreAllFound()
    {
        var graph = new Graph();
        Line(graph, "Panel", "A", new Point(0, 0), new Point(0, 50), new Point(-40, 50));
        Line(graph, "Panel", "B", new Point(0, 0), new Point(0, 50), new Point(40, 50));

        Assert.Equal(2, EdgeHitTester.AllNearest(graph, new Point(2, 20), 8).Count);
        Assert.Equal("B", Assert.Single(EdgeHitTester.AllNearest(graph, new Point(30, 52), 8)).Edge.Target);
        Assert.Empty(EdgeHitTester.AllNearest(graph, new Point(30, 80), 8));
    }

    [Theory]
    [InlineData(LoadDepth.GroupLoads)]
    [InlineData(LoadDepth.EveryCircuit)]
    public void EveryCircuitCanBeReachedFromTheDrawnLines(LoadDepth depth)
    {
        SysEdge Feed(string load, long circuit) => new()
        {
            SourceId = "P", TargetId = load, Kind = EdgeKind.Modeled,
            Metadata = new Dictionary<string, object?> { [OneLineView.CircuitIdKey] = circuit },
        };
        var source = new SystemGraph
        {
            SystemTypeName = "PowerCircuit",
            Discipline = Discipline.Electrical,
            RootNodeId = "P",
            Nodes =
            [
                new() { Id = "P", ElementId = 1, Kind = NodeKind.Panel },
                new() { Id = "L1", ElementId = 2, Kind = NodeKind.Terminal, Category = "Lights" },
                new() { Id = "L2", ElementId = 3, Kind = NodeKind.Terminal, Category = "Lights" },
            ],
            Edges = [Feed("L1", 11), Feed("L2", 12)],
        };

        var drawn = OneLineView.Apply(source, new OneLineSettings { Depth = depth });

        Assert.Equal([11L, 12L], drawn.Edges.SelectMany(e => CircuitLines.Behind(source, e))
            .Select(e => (long)e.Metadata[OneLineView.CircuitIdKey]!).Order());
    }

    private static RunStretch Stretch(int node, double length, string title, string? flow, string? size) =>
        new() { Piece = new RunPiece(node, length, true), Title = title, Flow = flow, Size = size };

    private static void Line(Graph graph, string from, string to, params Point[] points)
    {
        var edge = graph.AddEdge(from, to);
        edge.GeometryEdge = new Microsoft.Msagl.Core.Layout.Edge { Curve = new Polyline(points) };
    }
}
