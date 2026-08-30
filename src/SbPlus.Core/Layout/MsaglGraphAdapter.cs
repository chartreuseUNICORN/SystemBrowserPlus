using Microsoft.Msagl.Drawing;
using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

public static class MsaglGraphAdapter
{
    private const int MaxLabelLength = 20;

    public static Graph ToDrawingGraph(SystemGraph systemGraph)
    {
        var graph = new Graph(systemGraph.SystemName);

        foreach (var node in systemGraph.Nodes)
        {
            var msaglNode = graph.AddNode(node.Id);
            msaglNode.LabelText = TruncateLabel(node.Name ?? node.Id);
            msaglNode.Attr.Shape = MapShape(node.Kind);
        }

        foreach (var edge in systemGraph.Edges)
        {
            var msaglEdge = graph.AddEdge(edge.SourceId, edge.TargetId);
            if (edge.Kind == EdgeKind.Logical)
            {
                msaglEdge.Attr.AddStyle(Style.Dashed);
            }
        }

        return graph;
    }

    private static Shape MapShape(NodeKind kind) => kind switch
    {
        NodeKind.Equipment => Shape.Box,
        NodeKind.Junction => Shape.Circle,
        NodeKind.Terminal => Shape.Diamond,
        NodeKind.Interface => Shape.DoubleCircle,
        _ => Shape.Box,
    };

    internal static string TruncateLabel(string label)
    {
        if (label.Length <= MaxLabelLength)
            return label;
        return label[..(MaxLabelLength - 1)] + "…";
    }
}
