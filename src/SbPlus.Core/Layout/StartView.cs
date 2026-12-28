using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

/// <summary>
/// Which part of a drawing the pane shows, in any discipline: a scale in pixels per drawing unit, and
/// the point in the middle of the pane. The whole drawing when it can be read at that size, otherwise
/// the part around the root of the system at a size that can.
/// </summary>
public readonly record struct StartView(double Scale, Point Center)
{
    /// <summary>The smallest scale at which labels can be read and fittings told apart.</summary>
    public const double ReadableScale = 0.6;

    /// <summary>Null when there is nothing to show or nowhere to show it.</summary>
    public static StartView? Of(Graph graph, SystemGraph? system, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (Whole(graph, width, height) is not { } whole) return null;
        if (whole.Scale >= ReadableScale) return whole;

        var root = (system?.RootNodeId is { } id ? graph.FindNode(id) : null)
            ?? graph.Nodes.OrderByDescending(n => n.Edges.Count()).ThenBy(n => n.Id, StringComparer.Ordinal).FirstOrDefault();
        return root is null ? whole : Around(graph, root.GeometryNode.Center, ReadableScale, width, height);
    }

    /// <summary>The whole drawing, however small that makes it.</summary>
    public static StartView? Whole(Graph graph, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (width <= 0 || height <= 0 || graph.GeometryGraph is not { } geometry) return null;

        var box = geometry.BoundingBox;
        if (box.IsEmpty || box.Width <= 0 && box.Height <= 0) return null;
        return new StartView(Math.Min(width / box.Width, height / box.Height), box.Center);
    }

    /// <summary>A point as near the middle as it goes without showing more empty pane than necessary.</summary>
    public static StartView Around(Graph graph, Point point, double scale, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var box = graph.GeometryGraph.BoundingBox;
        return new StartView(scale, new Point(
            Near(point.X, box.Left, box.Right, width / scale / 2),
            Near(point.Y, box.Bottom, box.Top, height / scale / 2)));

        static double Near(double at, double from, double to, double half) =>
            to - from <= 2 * half ? (from + to) / 2 : Math.Min(Math.Max(at, from + half), to - half);
    }
}
