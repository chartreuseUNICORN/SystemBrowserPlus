using System.Globalization;
using System.Text;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Serialization;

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
        var recolors = new HashSet<string>();
        foreach (var node in graph.Nodes)
        {
            if (SymbolPlacement.Of(node) is not { Glyph: { } glyph } placement || node.GeometryNode is null)
                continue;

            var center = node.GeometryNode.Center;
            svg.Append(CultureInfo.InvariantCulture, $"    <g transform=\"translate({center.X:0.##},{-center.Y:0.##})\">\n");
            svg.Append(CultureInfo.InvariantCulture, $"      <g transform=\"rotate({90 * placement.QuarterTurns})\" stroke=\"{Hex(placement.Stroke)}\" stroke-width=\"{placement.LineWidth}\" stroke-linejoin=\"round\">\n");
            foreach (var image in glyph.Images)
                AppendImage(svg, image, placement, recolors);
            foreach (var path in glyph.Paths)
            {
                var fill = path.Fill switch
                {
                    GlyphFill.Body => Hex(placement.Fill),
                    GlyphFill.Solid => Hex(placement.Stroke),
                    _ => "none",
                };
                var offset = path.X == 0 && path.Y == 0
                    ? ""
                    : NumberText.Invariant($" transform=\"translate({path.X:0.##},{path.Y:0.##})\"");
                svg.Append($"        <path d=\"{path.Data}\" fill=\"{fill}\"{offset}/>\n");
            }

            svg.Append("      </g>\n");
            for (var i = 0; i < glyph.Texts.Count; i++)
            {
                var text = glyph.Texts[i];
                var (x, y) = placement.Rotated(text.X, text.Y);
                AppendText(svg, placement.Texts[i], x, y, text.Size);
            }

            if (placement.LabelWidth > 0)
            {
                var (x, y) = placement.LabelOffset;
                AppendText(svg, node.LabelText, x, y, node.Label.FontSize);
            }

            svg.Append("    </g>\n");
        }

        return svg.ToString();
    }

    /// <summary>Pictures are embedded, so the exported file stands on its own.</summary>
    /// <param name="recolors">Colours that already have their filter in the document.</param>
    private static void AppendImage(StringBuilder svg, GlyphImage image, SymbolPlacement placement, HashSet<string> recolors)
    {
        if ((image.File ?? placement.TypeImage) is not { } file || !File.Exists(file)) return;
        var type = Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" ? "jpeg" : "png";
        var filter = "";
        if (image.Recolor && image.File is not null)
        {
            var color = Hex(placement.Stroke);
            var id = "recolor-" + color.Substring(1);
            filter = $" filter=\"url(#{id})\"";
            if (recolors.Add(color))
                svg.Append($"        <filter id=\"{id}\" x=\"0\" y=\"0\" width=\"1\" height=\"1\" color-interpolation-filters=\"sRGB\"><feFlood flood-color=\"{color}\"/><feComposite operator=\"in\" in2=\"SourceAlpha\"/></filter>\n");
        }

        svg.Append(CultureInfo.InvariantCulture,
            $"        <image x=\"{image.X - image.Width / 2:0.##}\" y=\"{image.Y - image.Height / 2:0.##}\" width=\"{image.Width}\" height=\"{image.Height}\"{filter} href=\"data:image/{type};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}\"/>\n");
    }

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
