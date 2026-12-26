using System.Text;
using System.Xml.Linq;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Riser;

public class PipeDataTests
{
    [Fact]
    public void Compact_AddsUpPiecesOfSplitPipes()
    {
        SysNode Node(string id, NodeKind kind, NodeRole role = NodeRole.None) =>
            new() { Id = id, ElementId = id[0], Kind = kind, Role = role };
        SysEdge Edge(string a, string b, double length) => new()
        {
            SourceId = a, TargetId = b, Kind = EdgeKind.Modeled,
            Metadata = new Dictionary<string, object?> { [PipeData.Length] = length, [PipeData.Rise] = 1.0, [PipeData.Size] = "4\"" },
        };
        var graph = new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, SystemIds = [1], RootNodeId = "a",
            Nodes = [Node("a", NodeKind.Equipment, NodeRole.HeatTransfer), Node("b", NodeKind.Segment), Node("c", NodeKind.Equipment, NodeRole.Load)],
            Edges = [Edge("a", "b", 3), Edge("b", "c", 4)],
        };

        var edge = Assert.Single(GraphCompactor.Compact(graph).Edges);

        Assert.Equal(7.0, edge.Metadata[PipeData.Length]);
        Assert.Equal(2.0, edge.Metadata[PipeData.Rise]);
        Assert.Equal("4\"", edge.Metadata[PipeData.Size]);
    }

    /// <summary>The pane lays the same drawing out again when a label changes or after a drag.</summary>
    [Fact]
    public void LayingOutAgain_ChangesNothing()
    {
        var graph = Plant.LoopOffLoop().Draw();
        List<string> Where() => graph.Nodes.Select(n => $"{n.Id} {n.GeometryNode.Center}")
            .Concat(graph.Edges.Select(e => $"{e.Source}-{e.Target} {e.GeometryEdge.Curve.Start} {e.GeometryEdge.Curve.End} {e.Attr.LineWidth}")).ToList();
        var before = Where();
        graph.Nodes.First().GeometryNode.Center += new Microsoft.Msagl.Core.Geometry.Point(40, 25);

        SchematicLayoutEngine.Layout(graph, Plant.Measure);

        Assert.Equal(before, Where());
    }

    [Fact]
    public void Svg_HasFloorLinesBeforeThePipes()
    {
        var graph = Plant.LoopOffLoop().Draw();
        using var stream = new MemoryStream();
        new SvgGraphWriter(stream, graph).Write();

        var svg = RiserSvg.InsertBehind(Encoding.UTF8.GetString(stream.ToArray()), RiserDiagram.Of(graph)!);

        var floor = svg.IndexOf(RiserSvg.FloorColor, StringComparison.Ordinal);
        Assert.InRange(floor, 0, svg.IndexOf("stroke=\"#0A4FC4\"", StringComparison.OrdinalIgnoreCase));
        var root = XDocument.Parse(svg.TrimStart('\uFEFF')).Root!;
        Assert.True((double)root.Attribute("width")! > RiserDiagram.Of(graph)!.Floors[0].Right - RiserDiagram.Of(graph)!.Floors[0].Left);
    }
}
