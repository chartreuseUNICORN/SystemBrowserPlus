using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Riser;

/// <summary>SVG for floor lines, crossings and pipe sizes, in the coordinates of <c>SvgGraphWriter</c>.</summary>
public static class RiserSvg
{
    public const string FloorColor = "#B4BCC4";
    public const string TextColor = "#404850";

    /// <summary>
    /// Puts the floor lines behind the pipes of a written SVG and widens the page to hold them; the
    /// writer only counts nodes and edges. The rest of the drawing goes last, with the symbols.
    /// </summary>
    public static string InsertBehind(string svg, RiserDiagram diagram) =>
        InsertBehind(svg, diagram.Floors, diagram.Bounds);

    /// <summary>
    /// The same for any drawing placed by rules; without floor lines it only widens the page for the
    /// labels. Other drawings stay as they are.
    /// </summary>
    public static string InsertBehind(string svg, Graph graph) =>
        RiserDiagram.Of(graph) is { } diagram ? InsertBehind(svg, diagram)
        : ConstructivePlan.Of(graph) is { } plan ? InsertBehind(svg, plan.Floors, plan.Bounds)
        : svg;

    private static string InsertBehind(string svg, IReadOnlyList<FloorLine> floors, Rectangle box)
    {
        var group = svg.IndexOf("<g", StringComparison.Ordinal);
        var end = group < 0 ? -1 : svg.IndexOf('>', group);
        if (end < 0) return svg;

        const double margin = 6;
        var head = svg[..group];
        head = Regex.Replace(head, @"(?<= width="")[^""]*", (box.Width + 2 * margin).ToString("0.##", CultureInfo.InvariantCulture));
        head = Regex.Replace(head, @"(?<= height="")[^""]*", (box.Height + 2 * margin).ToString("0.##", CultureInfo.InvariantCulture));
        var open = NumberText.Invariant($"<g transform=\"translate({margin - box.Left:0.##},{margin + box.Top:0.##})\">\n");
        return head + open + Behind(floors) + svg[(end + 1)..];
    }

    /// <summary>Floor lines, which every pipe is drawn over.</summary>
    private static string Behind(IReadOnlyList<FloorLine> floors)
    {
        var svg = new StringBuilder();
        foreach (var floor in floors)
        {
            svg.Append(CultureInfo.InvariantCulture, $"    <path d=\"M {floor.Left:0.##} {-floor.Y:0.##} H {floor.Right:0.##}\" stroke=\"{FloorColor}\" stroke-width=\"0.8\" fill=\"none\"/>\n");
            Text(svg, floor.Name, floor.Left, -floor.Y - RiserDiagram.FloorTextHeight * 0.7, RiserDiagram.FloorTextHeight, "start");
        }

        return svg.ToString();
    }

    /// <summary>Breaks in the lines that pass under others, and pipe sizes.</summary>
    public static string InFront(RiserDiagram diagram)
    {
        var svg = new StringBuilder();
        foreach (var crossing in diagram.Crossings)
        {
            double x = crossing.At.X, y = -crossing.At.Y;
            var half = RiserDiagram.GapLength / 2;
            var wide = crossing.Under.Attr.LineWidth + 2;
            svg.Append(CultureInfo.InvariantCulture, $"    <path d=\"M {x:0.##} {y - half:0.##} V {y + half:0.##}\" stroke=\"#FFFFFF\" stroke-width=\"{wide:0.##}\" fill=\"none\"/>\n");
            svg.Append(CultureInfo.InvariantCulture, $"    <path d=\"M {x - wide / 2 - 0.5:0.##} {y:0.##} H {x + wide / 2 + 0.5:0.##}\" stroke=\"{Hex(crossing.Over.Attr.Color)}\" stroke-width=\"{crossing.Over.Attr.LineWidth:0.##}\" fill=\"none\"/>\n");
        }

        foreach (var text in diagram.Texts)
            Text(svg, text.Text, text.Center.X, -text.Center.Y, RiserDiagram.SizeTextHeight, "middle");
        return svg.ToString();
    }

    private static void Text(StringBuilder svg, string text, double x, double y, double size, string anchor) =>
        svg.Append(CultureInfo.InvariantCulture,
            $"    <text x=\"{x:0.##}\" y=\"{y:0.##}\" text-anchor=\"{anchor}\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"{size}\" fill=\"{TextColor}\">{System.Security.SecurityElement.Escape(text)}</text>\n");

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
