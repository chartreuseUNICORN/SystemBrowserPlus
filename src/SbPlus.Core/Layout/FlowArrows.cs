using System.Globalization;
using System.Text;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Electrical;
using SbPlus.Core.Model;
using Edge = Microsoft.Msagl.Drawing.Edge;
using Point = Microsoft.Msagl.Core.Geometry.Point;

namespace SbPlus.Core.Layout;

/// <summary>A solid triangle on a line, in geometry coordinates (Y up).</summary>
public sealed record FlowArrow(Edge Edge, Point Tip, Point Left, Point Right);

/// <summary>
/// Flow arrows in the middle of lines. MSAGL only draws heads at line ends, so its own are turned
/// off and these are drawn on top, by the pane and by the SVG export. Positions are read from the
/// lines as they lie at the time of the call, so ask again after a layout or a drag.
/// </summary>
public static class FlowArrows
{
    private const double Length = 9;
    private const double HalfWidth = 3;

    /// <summary>On the drawing's copy of a line: true when its arrow points to the line's target.</summary>
    private const string Key = "FlowArrow";

    /// <summary>
    /// Attaches each line's data and decides which lines carry an arrow: one per run between
    /// components, on its middle line, and none where the direction is unknown.
    /// </summary>
    internal static void Assign(IReadOnlyList<(Edge Drawn, SysEdge Line)> lines, SystemGraph graph)
    {
        // Circuits are always drawn from the feeding side to the fed side. A spare or space feeds nothing.
        FlowSense Sense(SysEdge line) =>
            graph.Discipline != Discipline.Electrical ? EdgeFlow.Get(line)
            : OneLineView.IsUnusedWay(line) ? FlowSense.Unknown
            : FlowSense.Forward;

        foreach (var (drawn, line) in lines)
        {
            drawn.Attr.ArrowheadAtSource = ArrowStyle.None;
            drawn.Attr.ArrowheadAtTarget = ArrowStyle.None;
            drawn.UserData = line;
        }

        foreach (var run in Runs(lines.Select(l => l.Line).ToList(), graph))
        {
            var (drawn, line) = lines[run[run.Count / 2]];
            var sense = Sense(line);
            if (sense == FlowSense.Unknown) continue;
            drawn.UserData = line with
            {
                Metadata = new Dictionary<string, object?>(line.Metadata.ToDictionary(m => m.Key, m => m.Value))
                {
                    [Key] = sense == FlowSense.Forward,
                },
            };
        }
    }

    /// <summary>Lines in order along each run; plain pipe and two-port fittings do not end a run.</summary>
    private static IEnumerable<List<int>> Runs(List<SysEdge> lines, SystemGraph graph)
    {
        var incident = graph.Nodes.ToDictionary(n => n.Id, _ => new List<int>(), StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            incident[lines[i].SourceId].Add(i);
            incident[lines[i].TargetId].Add(i);
        }

        var passThrough = graph.Nodes
            .Where(n => n.Kind is NodeKind.Segment or NodeKind.InlineComponent && incident[n.Id].Count == 2)
            .Select(n => n.Id).ToHashSet(StringComparer.Ordinal);

        var seen = new HashSet<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!seen.Add(i)) continue;
            var run = Walk(i, lines[i].SourceId);
            run.Reverse();
            run.Add(i);
            run.AddRange(Walk(i, lines[i].TargetId));
            yield return run;
        }

        List<int> Walk(int line, string node)
        {
            var found = new List<int>();
            while (passThrough.Contains(node))
            {
                line = incident[node][0] == line ? incident[node][1] : incident[node][0];
                if (!seen.Add(line)) break;
                found.Add(line);
                node = lines[line].SourceId == node ? lines[line].TargetId : lines[line].SourceId;
            }

            return found;
        }
    }

    /// <summary>The arrows of a laid-out graph.</summary>
    public static IEnumerable<FlowArrow> Of(Graph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        foreach (var edge in graph.Edges)
        {
            if ((edge.UserData as SysEdge)?.Metadata.GetValueOrDefault(Key) is not bool toTarget
                || edge.GeometryEdge?.Curve is not { } curve
                || Middle(curve) is not var (at, along, room))
                continue;

            if (!toTarget) along = -along;
            var length = Math.Min(Length, room * 0.8);
            var half = HalfWidth * length / Length;
            var tip = at + along * (length / 2);
            var tail = at - along * (length / 2);
            var across = new Point(-along.Y, along.X) * half;
            yield return new FlowArrow(edge, tip, tail + across, tail - across);
        }
    }

    /// <summary>
    /// The point halfway along a line, its direction there, and the straight room around it. An
    /// arrow never sits on a corner: it slides along its leg to clear one, and a leg too short for
    /// it gives way to the longest.
    /// </summary>
    private static (Point At, Point Along, double Room)? Middle(ICurve curve)
    {
        if (Legs(curve) is not { } legs)
        {
            var parameter = curve.GetParameterAtLength(curve.Length / 2);
            var slope = curve.Derivative(parameter);
            return slope.Length < 1e-6 ? null : (curve[parameter], slope.Normalize(), curve.Length);
        }

        legs = legs.Where(l => (l.B - l.A).Length > 1e-6).ToList();
        var left = legs.Sum(l => (l.B - l.A).Length) / 2;
        // Too short to show a direction.
        if (left < 2) return null;

        foreach (var (a, b) in legs)
        {
            var length = (b - a).Length;
            if (left > length)
            {
                left -= length;
                continue;
            }

            if (length < Length + 2) break;
            var along = (b - a) / length;
            const double clear = Length / 2 + 1;
            return (a + along * Math.Min(Math.Max(left, clear), length - clear), along, length);
        }

        var (from, to) = legs.OrderByDescending(l => (l.B - l.A).Length).First();
        return ((from + to) / 2, (to - from).Normalize(), (to - from).Length);
    }

    /// <summary>The straight legs of a line, or null when it is curved.</summary>
    private static List<(Point A, Point B)>? Legs(ICurve curve)
    {
        switch (curve)
        {
            case LineSegment line:
                return [(line.Start, line.End)];
            case Polyline polyline:
                var points = polyline.ToList();
                return points.Skip(1).Select((p, i) => (points[i], p)).ToList();
            case Curve c when c.Segments.All(s => s is LineSegment):
                return c.Segments.Select(s => (s.Start, s.End)).ToList();
            default:
                return null;
        }
    }

    /// <summary>The same arrows for the SVG export, in the coordinates of <c>SvgGraphWriter</c>.</summary>
    public static string Svg(Graph graph)
    {
        var svg = new StringBuilder();
        foreach (var arrow in Of(graph))
        {
            var c = arrow.Edge.Attr.Color;
            svg.Append(CultureInfo.InvariantCulture,
                $"    <path d=\"M {arrow.Tip.X:0.##} {-arrow.Tip.Y:0.##} L {arrow.Left.X:0.##} {-arrow.Left.Y:0.##} L {arrow.Right.X:0.##} {-arrow.Right.Y:0.##} Z\" fill=\"#{c.R:X2}{c.G:X2}{c.B:X2}\"/>\n");
        }

        return svg.ToString();
    }
}
