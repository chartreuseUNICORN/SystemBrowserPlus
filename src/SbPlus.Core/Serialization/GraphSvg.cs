using System.Globalization;
using System.Text;
using Microsoft.Msagl.Drawing;

namespace SbPlus.Core.Serialization;

/// <summary>The SVG that MSAGL writes for a laid-out graph, the same on every target.</summary>
public static class GraphSvg
{
    public static string Write(Graph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        // MSAGL fits the box to the nodes and lines for its page and leaves it so. The pane draws its background
        // from the box, and the layout made it larger, to hold labels and floor lines.
        var box = graph.BoundingBox;
        using var stream = new MemoryStream();
        new SvgGraphWriter(stream, graph).Write();
        var svg = Encoding.UTF8.GetString(stream.ToArray());
#if NETFRAMEWORK
        // The offset of the page is the only number MSAGL writes without a format, so it has 15 digits here.
        // MSAGL turns the graph upside down while it writes, so the offset is the top.
        var (x, y) = (-graph.BoundingBox.Left, graph.BoundingBox.Top);
        var written = string.Format(CultureInfo.InvariantCulture, "translate({0},{1})", x, y);
        var at = svg.IndexOf(written, StringComparison.Ordinal);
        if (at >= 0)
            svg = svg.Remove(at, written.Length)
                .Insert(at, NumberText.Invariant($"translate({x},{y})"));
#endif
        graph.GeometryGraph.BoundingBox = box;
        return svg;
    }
}
