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
        return svg;
    }
}
