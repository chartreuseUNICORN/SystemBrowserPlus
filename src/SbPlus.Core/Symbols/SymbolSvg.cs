using System.Globalization;
using System.Text;
using Microsoft.Msagl.Drawing;

namespace SbPlus.Core.Symbols;

/// <summary>
/// SVG for the symbols of a laid-out graph, in the coordinates <c>SvgGraphWriter</c> uses
/// (geometry with Y negated), for insertion into the document it writes.
/// </summary>
public static class SymbolSvg
{
    public static string Render(Graph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var svg = new StringBuilder();
        foreach (var node in graph.Nodes)
        {
            if (SymbolPlacement.Of(node) is not { Glyph: { } glyph } placement || node.GeometryNode is null)
                continue;

            var center = node.GeometryNode.Center;
            svg.Append(CultureInfo.InvariantCulture, $"    <g transform=\"translate({center.X:0.##},{-center.Y:0.##})\">\n");
            svg.Append(CultureInfo.InvariantCulture, $"      <g transform=\"rotate({90 * placement.QuarterTurns})\" stroke=\"{Hex(placement.Stroke)}\" stroke-width=\"{placement.LineWidth}\" stroke-linejoin=\"round\">\n");
            foreach (var path in glyph.Paths)
            {
                var fill = path.Fill switch
                {
                    GlyphFill.Body => Hex(placement.Fill),
                    GlyphFill.Solid => Hex(placement.Stroke),
                    _ => "none",
                };
                svg.Append($"        <path d=\"{path.Data}\" fill=\"{fill}\"/>\n");
            }

            svg.Append("      </g>\n");
            if (glyph.Text is not null)
                AppendText(svg, glyph.Text, 0, 0, SymbolTextSize);
            if (placement.LabelWidth > 0)
            {
                var (x, y) = placement.LabelOffset;
                AppendText(svg, node.LabelText, x, y, node.Label.FontSize);
            }

            svg.Append("    </g>\n");
        }

        return svg.ToString();
    }

    /// <summary>Font size of the letters inside a symbol.</summary>
    public const double SymbolTextSize = 10;

    private static void AppendText(StringBuilder svg, string text, double x, double y, double size)
    {
        var lines = text.Split('\n');
        var lineHeight = size * 1.17;
        for (var i = 0; i < lines.Length; i++)
        {
            var lineY = y + (i - (lines.Length - 1) / 2.0) * lineHeight;
            svg.Append(CultureInfo.InvariantCulture,
                $"      <text x=\"{x:0.##}\" y=\"{lineY:0.##}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"{size}\" fill=\"#000000\">{Escape(lines[i])}</text>\n");
        }
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
