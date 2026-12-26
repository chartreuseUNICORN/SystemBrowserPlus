using System.Globalization;
using System.Text.RegularExpressions;
using SbPlus.Core.Electrical;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// Places an electrical one-line: sources at the top, every board centred over what it feeds,
/// circuits left to right by number. Works on the graphs of
/// <see cref="ElectricalGraphAssembler"/>, reduced or not by <see cref="OneLineView"/>, whose
/// edges run from the feeding board to what it feeds. The result depends only on the graph's
/// content, never on the order of its nodes and edges. The rules are in
/// <c>docs/design/electrical-one-line-layout.md</c>.
/// </summary>
public sealed partial class OneLineLayout(OneLineLayoutOptions? options = null) : INodePlacer
{
    /// <summary>Edge metadata written by the extractor: free text such as "2,4,6".</summary>
    private const string CircuitNumberKey = "CircuitNumber";

    private readonly OneLineLayoutOptions _options = options ?? new OneLineLayoutOptions();

    private enum Tier { Numbered, Unnumbered, GroupedLoads, CountNote }

    /// <summary>What decides the place of one edge among the circuits of its board.</summary>
    private readonly record struct Slot(Tier Tier, long Number, string Text, long CircuitId);

    /// <summary>
    /// A node with everything drawn below it. Left and Right are the distances from the node's
    /// centre to the outer edges of that whole band.
    /// </summary>
    private readonly record struct Band(double Left, double Right, bool FansOut);

    public Placement Place(SystemGraph graph, IReadOnlyDictionary<string, (double Width, double Height)> sizes)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(sizes);

        var (roots, children) = BuildForest(graph);

        var tallest = children.Keys.Select(id => sizes[id].Height).DefaultIfEmpty(0).Max();
        var rowStep = Math.Max(_options.RowSpacing, tallest + _options.MinClearance);

        var bands = new Dictionary<string, Band>();
        var offsets = new Dictionary<string, double>();
        var placed = new List<PlacedNode>(graph.Nodes.Count);
        double right = 0;
        foreach (var root in roots)
        {
            var band = Measure(root);
            if (placed.Count > 0) right += _options.RootGap;
            Assign(root, right + band.Left, 0);
            right += band.Left + band.Right;
        }

        StackUnconnected();
        return new Placement(placed, []);

        // Children are laid out from zero, then expressed relative to the parent, which goes
        // midway between the first and the last of them.
        Band Measure(string id)
        {
            var half = sizes[id].Width / 2;
            var below = children[id];
            if (below.Count == 0)
                return bands[id] = new Band(half, half, false);

            double edge = 0;
            var fansOut = below.Count > 1;
            for (var i = 0; i < below.Count; i++)
            {
                var band = Measure(below[i]);
                fansOut |= band.FansOut;
                if (i > 0)
                    edge += _options.SlotSpacing
                        + (band.FansOut || bands[below[i - 1]].FansOut ? _options.SubtreeGap : 0);
                offsets[below[i]] = edge + band.Left;
                edge += band.Left + band.Right;
            }

            var centre = (offsets[below[0]] + offsets[below[^1]]) / 2;
            foreach (var child in below)
                offsets[child] -= centre;

            return bands[id] = new Band(Math.Max(half, centre), Math.Max(half, edge - centre), fansOut);
        }

        void Assign(string id, double x, int row)
        {
            placed.Add(new PlacedNode(id, x, -row * rowStep));
            foreach (var child in children[id])
                Assign(child, x + offsets[child], row + 1);
        }

        // Nodes on no circuit at all: one column to the right, centred on the height of the rest.
        void StackUnconnected()
        {
            var rest = Ordered(graph.Nodes.Where(n => !children.ContainsKey(n.Id))).ToList();
            if (rest.Count == 0) return;

            var left = placed.Count > 0 ? right + _options.RootGap : 0;
            var middle = placed.Count > 0 ? placed.Min(p => p.Y) / 2 : 0;
            var top = middle
                + (rest.Sum(n => sizes[n.Id].Height) + (rest.Count - 1) * _options.MinClearance) / 2;
            foreach (var node in rest)
            {
                var (width, height) = sizes[node.Id];
                placed.Add(new PlacedNode(node.Id, left + width / 2, top - height / 2));
                top -= height + _options.MinClearance;
            }
        }
    }

    /// <summary>
    /// Gives every fed node one parent. With several feeds that is the feeder lowest in the
    /// drawing, so a node is always below everything that feeds it; feeds that close a cycle do
    /// not count. The remaining feeds are only lines.
    /// </summary>
    private (List<string> Roots, Dictionary<string, List<string>> Children) BuildForest(SystemGraph graph)
    {
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        var edges = graph.Edges
            .Where(e => e.SourceId != e.TargetId && nodes.ContainsKey(e.SourceId) && nodes.ContainsKey(e.TargetId))
            .ToList();
        var fedBy = edges.GroupBy(e => e.SourceId)
            .ToDictionary(g => g.Key, g => InSlotOrder(g, nodes));
        var fed = edges.Select(e => e.TargetId).ToHashSet();

        // Depth first from the real sources, then from boards that only feed each other, the
        // one the drawing was made for first.
        var starts = Ordered(graph.Nodes.Where(n => n.Kind == NodeKind.Panel || fedBy.ContainsKey(n.Id)))
            .OrderBy(n => fed.Contains(n.Id))
            .ThenBy(n => n.Id != graph.RootNodeId);
        var open = new HashSet<string>();
        var closed = new HashSet<string>();
        var closing = new HashSet<(string From, string To)>();
        var finished = new List<string>();
        foreach (var start in starts)
            Visit(start.Id);
        finished.Reverse();

        // Without the closing feeds, reverse finishing order puts every feeder before what it feeds.
        var row = finished.ToDictionary(id => id, _ => 0);
        var parent = new Dictionary<string, string>();
        foreach (var id in finished)
        {
            foreach (var child in Fed(id))
            {
                if (closing.Contains((id, child))) continue;

                var better = !parent.TryGetValue(child, out var current)
                    || row[id] > row[current]
                    || (row[id] == row[current] && Ordered([nodes[id], nodes[current]]).First().Id == id);
                if (!better) continue;

                parent[child] = id;
                row[child] = row[id] + 1;
            }
        }

        return (
            Ordered(finished.Where(id => !parent.ContainsKey(id)).Select(id => nodes[id])).Select(n => n.Id).ToList(),
            finished.ToDictionary(id => id, id => Fed(id).Where(c => parent.GetValueOrDefault(c) == id).ToList()));

        List<string> Fed(string id) => fedBy.GetValueOrDefault(id) ?? [];

        void Visit(string id)
        {
            if (closed.Contains(id) || !open.Add(id)) return;

            foreach (var child in Fed(id))
            {
                if (open.Contains(child))
                    closing.Add((id, child));
                else
                    Visit(child);
            }

            open.Remove(id);
            closed.Add(id);
            finished.Add(id);
        }
    }

    /// <summary>What one board feeds, left to right. A node on several circuits takes the first of them.</summary>
    private List<string> InSlotOrder(IEnumerable<SysEdge> edges, Dictionary<string, SysNode> nodes) =>
        edges.Select(e => (Node: nodes[e.TargetId], Slot: SlotOf(e, nodes[e.TargetId])))
            .OrderBy(s => s.Slot.Tier)
            .ThenBy(s => _options.SlotOrder == SlotOrder.OddEven && s.Slot.Number % 2 == 0)
            .ThenBy(s => s.Slot.Number)
            .ThenBy(s => s.Slot.Text, StringComparer.Ordinal)
            .ThenBy(s => s.Slot.CircuitId)
            // A summary borrows the element id of whichever member came first, so only its own id is stable.
            .ThenBy(s => IsSummary(s.Slot.Tier) ? 0 : s.Node.ElementId)
            .ThenBy(s => s.Node.Id, StringComparer.Ordinal)
            .Select(s => s.Node.Id)
            .Distinct()
            .ToList();

    private static bool IsSummary(Tier tier) => tier is Tier.GroupedLoads or Tier.CountNote;

    private static Slot SlotOf(SysEdge edge, SysNode target)
    {
        // A spare or space says so in its metadata; the summaries of OneLineView do not.
        if (target.Kind == NodeKind.CircuitSummary && !target.Metadata.ContainsKey(OneLineView.CircuitKindKey))
        {
            var unusedWays = edge.InlineComponents.Any(c => c.Kind == NodeKind.CircuitSummary);
            return new Slot(unusedWays ? Tier.CountNote : Tier.GroupedLoads, 0, "", 0);
        }

        var text = Text(edge, CircuitNumberKey) ?? "";
        var circuitId = long.TryParse(
            Text(edge, OneLineView.CircuitIdKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : long.MaxValue;

        return FirstPole(text) is { } number
            ? new Slot(Tier.Numbered, number, text, circuitId)
            : new Slot(Tier.Unnumbered, 0, text, circuitId);
    }

    /// <summary>
    /// The number a circuit sorts by: 2 for "2,4,6". The last digits of the first pole count, so
    /// that a panel prefix is skipped: 10 for "LP1-10,12".
    /// </summary>
    private static long? FirstPole(string circuitNumber) =>
        long.TryParse(LastDigits().Match(circuitNumber.Split(',')[0]).Value,
            NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    [GeneratedRegex("[0-9]+(?=[^0-9]*$)")]
    private static partial Regex LastDigits();

    private static string? Text(SysEdge edge, string key) =>
        Convert.ToString(edge.Metadata.GetValueOrDefault(key), CultureInfo.InvariantCulture);

    private static IOrderedEnumerable<SysNode> Ordered(IEnumerable<SysNode> nodes) =>
        nodes.OrderBy(n => n.ElementId).ThenBy(n => n.Id, StringComparer.Ordinal);
}
