using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Symbols;
using Xunit;
using Edge = Microsoft.Msagl.Drawing.Edge;

namespace SbPlus.Core.Tests.Riser;

/// <summary>At every tee the run is drawn straight and the branch square to it.</summary>
public class TeeShapeTests
{
    /// <summary>Direction, on screen, in which a line leaves one of its ends.</summary>
    private static Point Leaving(Edge line, string from)
    {
        var parts = ((Curve)line.GeometryEdge.Curve).Segments.Where(s => (s.Start - s.End).Length > 0.01).ToList();
        if (parts.Count == 0) return new Point();
        return (line.Source == from ? parts[0].End - parts[0].Start : parts[^1].Start - parts[^1].End).Normalize();
    }

    private static bool AreOpposite(Point a, Point b) => (a + b).Length < 0.01;

    /// <summary>The tees whose run is not drawn straight, and how many tees have a known run.</summary>
    private static (List<string> Bent, int Count) Check(Graph graph)
    {
        var nodes = ((SbPlus.Core.Riser.RiserDiagram)graph.UserData).Graph.Nodes.ToDictionary(n => n.Id);
        var bent = new List<string>();
        var count = 0;
        foreach (var tee in graph.Nodes.Where(n => n.Edges.Count() == 3 && nodes[n.Id].Kind == NodeKind.Junction))
        {
            var lines = tee.Edges.ToList();
            SysNode Far(Edge e) => nodes[e.Source == tee.Id ? e.Target : e.Source];
            foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 1), (1, 2, 0) })
            {
                if (!JunctionRun.Joins(nodes[tee.Id], (SysEdge)lines[a].UserData, Far(lines[a]), (SysEdge)lines[b].UserData, Far(lines[b]))) continue;
                count++;
                Point run = Leaving(lines[a], tee.Id), other = Leaving(lines[b], tee.Id), branch = Leaving(lines[c], tee.Id);
                if (!AreOpposite(run, other) || Math.Abs(run * branch) > 0.01) bent.Add(tee.Id);
            }
        }

        return (bent, count);
    }

    internal static void AssertShaped(Graph graph, int tees)
    {
        var (bent, count) = Check(graph);
        Assert.Empty(bent);
        Assert.Equal(tees, count);
        Assert.Null(RiserLayoutTests.FirstOverlap(graph));
        Assert.Null(RiserLayoutTests.FirstCollision(graph));
    }

    [Fact]
    public void RealChilledWater_KeepsTheShapeOfEveryTee()
    {
        var graph = Plant.Draw(ChilledWater.Read());
        AssertShaped(graph, 9);
        // The chillers feed the header from the side, one above the other, with the cap beyond the last.
        Assert.True(AreOpposite(Leaving(Line(graph, "T1352038", "K1351902"), "T1352038"), Leaving(Line(graph, "T1352038", "T1352085"), "T1352038")));
    }

    private static Edge Line(Graph g, string a, string b) => g.Edges.Single(e => (e.Source, e.Target) == (a, b) || (e.Source, e.Target) == (b, a));

    [Fact]
    public void ACap_FacesTheMain_WhateverTheFlow()
    {
        var graph = Plant.Draw(ChilledWater.Read());
        var caps = graph.Nodes.Where(n => n.Id[0] == 'K').ToList();
        Assert.Equal(5, caps.Count);
        foreach (var cap in caps)
        {
            var placement = SymbolPlacement.Of(cap)!;
            var (x, y) = placement.Rotated(placement.Glyph!.Ports[0].X, placement.Glyph.Ports[0].Y);
            var way = Leaving(cap.Edges.Single(), cap.Id);
            Assert.True(x * way.X - y * way.Y > 0, cap.Id);
        }
    }

    [Fact]
    public void WithoutConnectorDirections_TheSystemStillDraws()
    {
        var graph = Plant.Draw(ChilledWater.Read(directions: false));
        Assert.Null(RiserLayoutTests.FirstOverlap(graph));
        Assert.Equal(0, Check(graph).Count);
    }

    /// <summary>One chiller and one pump stand level, so the line between them has to step aside for the tee.</summary>
    [Fact]
    public void ALevelLine_StepsAsideForItsTee()
    {
        var graph = Plant.Draw(ChilledWater.Read(lines: """
            S|CH-1|T1|-|0 0 -1|5
            S|T1|K1|1 0 0|-|2
            S|T1|CHP-1|-1 0 0|-|9
            S|CHP-1|AHU-1|-|-|9
            R|AHU-1|CH-1|-|-|9
            """));
        AssertShaped(graph, 1);
        Assert.Equal(graph.FindNode("CH-1").GeometryNode.Center.Y, graph.FindNode("CHP-1").GeometryNode.Center.Y, 2);
    }

    /// <summary>A drain or a capped spare on the branch of a tee turns off the main.</summary>
    [Fact]
    public void ACapOnTheBranch_TurnsOff()
    {
        var graph = Plant.Draw(ChilledWater.Read(lines: """
            S|CH-1|T1|-|-1 0 0|5
            S|T1|K1|0 0 -1|-|2
            S|T1|AHU-1|1 0 0|-|9
            R|AHU-1|CH-1|-|-|9
            """));
        AssertShaped(graph, 1);
    }

    /// <summary>A bullhead is entered from the side even when its two legs differ in length.</summary>
    [Fact]
    public void ABullhead_IsEnteredFromTheSide()
    {
        var graph = Plant.Draw(ChilledWater.Read(lines: """
            S|CH-1|T1|-|0 0 -1|5
            S|T1|CHP-1|1 0 0|-|2
            S|T1|CHP-2|-1 0 0|-|40
            S|CHP-1|T2|-|1 0 0|2
            S|CHP-2|T2|-|-1 0 0|40
            S|T2|AHU-1|0 0 1|-|9
            R|AHU-1|CH-1|-|-|9
            """));
        AssertShaped(graph, 2);
        double Y(string id) => graph.FindNode(id).GeometryNode.Center.Y;
        Assert.Equal((Y("CHP-1") + Y("CHP-2")) / 2, Y("T1"), 1);
    }

    /// <summary>A tap has the direction of the pipe it is cut into, so only its connector tells the branch.</summary>
    [Fact]
    public void ATapOnAPipe_IsTheBranch_ThoughItPointsAlongThePipe()
    {
        SysNode Node(string id, long element, int? tap = null) => new()
        {
            Id = id, ElementId = element, Kind = NodeKind.Junction,
            Metadata = tap is null ? [] : new Dictionary<string, object?> { [DuctTreeLayout.TapConnectorKey] = tap },
        };
        SysEdge To(string id, int connector, double x) => new()
        {
            SourceId = "j0", TargetId = id, Kind = EdgeKind.Modeled,
            SourceEnd = new EdgeEndpoint { ConnectorId = connector, WorldNormal = new Vector3(x, 0, 0) },
        };
        var tap = Node("j0", 1, 5);
        // The next junction on the same pipe names this junction's own tap as its end.
        (SysEdge Line, SysNode Far) end = (To("a", 0, -1), Node("a", 2)), along = (To("j1", 5, 1), Node("j1", 1, 6)), branch = (To("b", 5, 1), Node("b", 3));
        Assert.True(JunctionRun.Joins(tap, end.Line, end.Far, along.Line, along.Far));
        Assert.False(JunctionRun.Joins(tap, end.Line, end.Far, branch.Line, branch.Far));
        Assert.False(JunctionRun.Joins(tap, along.Line, along.Far, branch.Line, branch.Far));
    }

    /// <summary>The return main runs on to one circulator, with the other on the branch, or splits to both.</summary>
    [Theory]
    [InlineData("-1 0 0", "0 0 -1", "1 0 0")]
    [InlineData("-1 0 0", "1 0 0", "0 0 -1")]
    [InlineData("0 0 1", "-1 0 0", "1 0 0")]
    public void CirculatorOfEachBoiler_KeepsTheShapeOfTheTee(string main, string first, string second)
    {
        AssertShaped(Plant.Draw(ChilledWater.Read(lines: $"""
            R|AHU-1|T2|-|0 0 1|9
            R|AHU-2|T2|-|1 0 0|9
            R|T2|T1|-1 0 0|{main}|20^
            R|T1|CHP-1|{first}|-|4^
            R|CHP-1|CH-1|-|-|3
            R|T1|CHP-2|{second}|-|4^
            R|CHP-2|CH-2|-|-|3
            """)), 2);
    }

    /// <summary>
    /// Headers of any size with units on any floor: nothing on top of anything, and every tee in
    /// shape, also with valves on any of the lines. When a third of the tees are connected at random, a few have no room for theirs.
    /// </summary>
    [Theory]
    [InlineData(false, 0, 0, 0, false)]
    [InlineData(true, 0.03, 0, 1, false)]
    [InlineData(false, 0.001, 3, 1, false)]
    [InlineData(true, 0.03, 3, 6, false)]
    [InlineData(false, 0.001, 3, 1, true)]
    [InlineData(true, 0.03, 3, 6, true)]
    public void RandomHeaders_KeepTheShapeOfEveryTee(bool anyArrangement, double allowed, int valves, int crowded, bool knownFlow)
    {
        int bent = 0, count = 0;
        var examples = new List<string>();
        var overlaps = new List<string>();
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var lines = new List<string>();
            var units = Enumerable.Range(1, 1 + random.Next(6)).Select(i => $"A{1 + random.Next(3)}-{i}").ToList();
            var chillers = Enumerable.Range(1, 1 + random.Next(3)).Select(i => $"CH-{i}").ToList();
            Header("S", chillers, "VS", 100);
            Header("S", units, "VS", 200);
            Header("R", units, "VR", 300);
            if (random.Next(2) == 0) chillers.Reverse();
            Header("R", chillers, "VR", 400);

            void Header(string side, List<string> on, string joint, int first)
            {
                string[] ends = ["-1 0 0", "1 0 0", "0 0 1"];
                string before = joint, next = "-";
                for (var i = 0; i < on.Count; i++)
                {
                    var way = anyArrangement && random.Next(3) == 0 ? ends.OrderBy(_ => random.Next()).ToArray() : ends;
                    lines.Add($"{side}|T{first + i}|{on[i]}|{way[2]}|-|{5 + random.Next(20)}");
                    lines.Add($"{side}|{before}|T{first + i}|{next}|{way[0]}|{5 + random.Next(20)}");
                    before = $"T{first + i}";
                    next = way[1];
                }

                lines.Add($"{side}|{before}|K{first}|{next}|-|3");
            }

            // Up to so many valves in a row on every other line, end caps included.
            for (var i = lines.Count - 1; i >= 0 && valves > 0; i--)
            {
                var part = lines[i].Split('|');
                if (random.Next(2) == 0) continue;
                var chain = new List<string> { part[1] };
                for (var v = random.Next(valves); v >= 0; v--) chain.Add($"V{i}-{v}");
                chain.Add(part[2]);
                lines.RemoveAt(i);
                lines.InsertRange(i, chain.Zip(chain.Skip(1), (a, b) =>
                    $"{part[0]}|{a}|{b}|{(a == part[1] ? part[3] : "-")}|{(b == part[2] ? part[4] : "-")}|2"));
            }

            var system = ChilledWater.Read(lines: string.Join('\n', lines));
            var graph = Plant.Draw(knownFlow ? Plant.WithFlow(system) : system);
            if (RiserLayoutTests.FirstOverlap(graph) is { } overlap) overlaps.Add($"{seed}: {overlap}");
            if (RiserLayoutTests.FirstCollision(graph) is { } collision) overlaps.Add($"{seed}: {collision}");
            if (RiserLayoutTests.FirstLineThroughASymbol(graph) is { } through) overlaps.Add($"{seed}: {through}");
            var result = Check(graph);
            count += result.Count;
            bent += result.Bent.Count;
            if (result.Bent.Count > 0) examples.Add($"{seed}: {string.Join(' ', result.Bent)}");
        }

        // Where tees, valves and equipment crowd together, a dead end can have no clear side left.
        Assert.True(overlaps.Count <= crowded, $"{overlaps.Count} drawings with overlaps, {bent} of {count} tees out of shape: {string.Join(", ", overlaps.Take(12))}");
        Assert.True(count > 3000 && bent <= allowed * count, $"{bent} of {count} tees are out of shape: {string.Join(", ", examples.Take(12))}");
    }
}
