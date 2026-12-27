using SbPlus.Core.Serialization;
using SbPlus.Core.Tests.Layout.Constructive;
using Xunit;

namespace SbPlus.Core.Tests.Serialization;

public class GraphSvgTests
{
    [Fact]
    public void Write_LeavesTheGraphAsItWas()
    {
        var graph = DuctFixtures.Draw(DuctFixtures.SupplyAir());
        var box = graph.BoundingBox;
        var centers = graph.Nodes.Select(n => n.GeometryNode.Center).ToList();

        var first = GraphSvg.Write(graph);

        Assert.Equal(box.LeftBottom, graph.BoundingBox.LeftBottom);
        Assert.Equal(box.RightTop, graph.BoundingBox.RightTop);
        Assert.Equal(centers, graph.Nodes.Select(n => n.GeometryNode.Center));
        Assert.Equal(first, GraphSvg.Write(graph));
    }
}
