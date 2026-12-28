using System.Globalization;
using System.Text.RegularExpressions;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Layout;

/// <summary>
/// Where a drawing of a branching piping system starts: where a supply comes in, where drainage
/// leaves, and where a vent ends in the open air. Told from the direction of flow, and otherwise from
/// equipment and open pipe ends.
/// </summary>
public static class SystemStart
{
    /// <summary>Two ends this close in height, in feet, are at the same height.</summary>
    private const double SameHeight = 3;

    private static readonly Regex Heats = new("heater|boiler", RegexOptions.IgnoreCase);

    /// <summary>
    /// What cold water comes from, apart from pumps and tanks. Anything can be fed by cold water, so what
    /// isn't known to supply it doesn't count.
    /// </summary>
    private static readonly Regex Supplies = new("booster|meter|backflow", RegexOptions.IgnoreCase);

    private static readonly Regex Expansion = new("expansion", RegexOptions.IgnoreCase);

    // 1 1/2", 1\u00BD", 0' - 6", 100 mm, 12,5 mm, 1,000 mm. A comma or space before three digits groups them.
    private static readonly Regex SizeText = new(
        @"^(?:(?<feet>\d+)\s*'\s*-?\s*)?(?:(?<whole>\d{1,3}(?:[,\s]\d{3})+(?:\.\d+)?|\d+(?:[.,]\d+)?)(?!\d|\s*[/\u2044]))?(?:[\s-]*(?:(?<top>\d+)\s*[/\u2044]\s*(?<bottom>\d+)|(?<part>[\u00BC-\u00BE\u2150-\u215E])))?",
        RegexOptions.CultureInvariant);

    /// <summary>Null when nothing in the graph says more than its own root does.</summary>
    public static string? Find(SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        bool Is(string kind) => graph.Classifications.Any(c => c?.StartsWith(kind, StringComparison.OrdinalIgnoreCase) == true);
        var isDrain = Is("Sanitary");
        var isVent = !isDrain && Is("Vent");
        var isColdWater = !isDrain && !isVent && Is("DomesticCold");
        var isHotWater = !isDrain && !isVent && Is("DomesticHot");

        var lines = graph.Nodes.ToDictionary(n => n.Id, _ => new List<FlowSense>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!lines.TryGetValue(edge.SourceId, out var source) || !lines.TryGetValue(edge.TargetId, out var target)) continue;
            // Forward means away from this node.
            var flow = EdgeFlow.Get(edge);
            source.Add(flow);
            target.Add(EdgeFlow.Invert(flow));
        }

        // The whole system flows out of a supply's source and into a drain's outlet. Air goes both ways in a vent.
        var wanted = isDrain ? FlowSense.Reverse : FlowSense.Forward;
        bool Flows(SysNode node) => !isVent && lines[node.Id].All(f => f == wanted);

        var ends = graph.Nodes.Where(n => lines[n.Id].Count > 0 && (Flows(n) || IsOpenEnd(n) || IsSource(n))).ToList();
        if (ends.Count == 0) return null;

        // In the largest part, and there what flow tells before what the shape tells.
        var reach = PartSizes(graph);
        var part = ends.Max(n => reach[n.Id]);
        ends = ends.Where(n => reach[n.Id] == part).ToList();
        ends = Best(ends, FlowRank);

        // Equipment stands where a supply starts; a drain can start at a pit and a vent at a roof cap, but not
        // at whatever connects above it.
        var outermost = ends.Min(n => FromEnd(Height(n)));
        ends = Best(ends, n => IsSource(n) && (!isDrain && !isVent || FromEnd(Height(n)) <= outermost) ? 1 : 0);
        if (isHotWater) ends = Best(ends, n => Heats.IsMatch(Text(n)) ? 1 : 0);

        // A vent ends at the top, whatever is left open below.
        if (isVent)
        {
            var top = ends.Min(n => FromEnd(Height(n)));
            ends = ends.Where(n => FromEnd(Height(n)) <= top + SameHeight).ToList();
        }

        // A main is larger than a stub that was left open, where all sizes are known.
        var sizes = ends.ToDictionary(n => n.Id, PipeSize, StringComparer.Ordinal);
        if (sizes.Values.All(s => s is not null)) ends = Best(ends, n => sizes[n.Id]!.Value);
        return ends
            .OrderBy(n => FromEnd(Height(n)))
            .ThenBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .First().Id;

        static List<SysNode> Best(List<SysNode> nodes, Func<SysNode, double> rank)
        {
            var best = nodes.Max(rank);
            return nodes.Where(n => rank(n) == best).ToList();
        }

        // Hot water only passes through a pump. Where its return comes back to the heater, not all flow leaves it.
        double FlowRank(SysNode node) =>
            Flows(node) ? isHotWater && IsPump(node) ? 1 : 3
                : isHotWater && IsSource(node) && !IsPump(node) && lines[node.Id].Contains(wanted) ? 2
                : 0;

        // Up from the bottom, or down from the top for a vent.
        double FromEnd(double? height) => height is { } h ? isVent ? -h : h : double.MaxValue;

        bool IsAgainstFlow(FlowSense flow) => !isVent && flow == EdgeFlow.Invert(wanted);

        bool IsOpenEnd(SysNode node) =>
            node.Kind == NodeKind.Segment && lines[node.Id].Count == 1 && !IsAgainstFlow(lines[node.Id][0]);

        // Not a fixture. A return coming back to a heater does not make it less of a source.
        bool IsSource(SysNode node) =>
            node.Kind == NodeKind.Equipment
            && node.Category?.Contains("Equipment", StringComparison.OrdinalIgnoreCase) == true
            && !lines[node.Id].All(IsAgainstFlow)
            && (!isColdWater || Flows(node) || !lines[node.Id].Any(IsAgainstFlow) && SuppliesColdWater(node));
    }

    private static string Text(SysNode node) => $"{node.Name} {node.Metadata.GetValueOrDefault(SymbolResolver.FamilyKey)}";

    private static bool IsPump(SysNode node) => SymbolResolver.BuiltIn(node) == SymbolKind.Pump;

    private static bool SuppliesColdWater(SysNode node) =>
        !Heats.IsMatch(Text(node)) && !Expansion.IsMatch(Text(node))
        && (SymbolResolver.BuiltIn(node) is SymbolKind.Pump or SymbolKind.Tank || Supplies.IsMatch(Text(node)));

    /// <summary>The graph with its root where the drawing should start, or as it is when that is not known.</summary>
    public static SystemGraph Apply(SystemGraph graph) =>
        Find(graph) is { } start && start != graph.RootNodeId ? graph with { RootNodeId = start } : graph;

    private static double? Height(SysNode node) => PipeData.Number(node.Metadata, PipeData.Z) ?? PipeData.Number(node.Metadata, PipeData.LevelElevation);

    /// <summary>
    /// The first measure in the size of a pipe, or null without one. Every pipe of a model has the same
    /// unit, except that feet come with inches.
    /// </summary>
    internal static double? PipeSize(SysNode node)
    {
        var text = PipeData.Text(node.Metadata, PipeData.Size) ?? "";
        var start = text.TakeWhile(c => !char.IsNumber(c)).Count();
        if (SizeText.Match(text[start..]) is not { Length: > 0 } match) return null;

        var size = 12 * Number("feet") + Number("whole");
        if (match.Groups["bottom"].Success) size += Number("top") / Math.Max(1, Number("bottom"));
        if (match.Groups["part"].Success) size += char.GetNumericValue(match.Groups["part"].Value[0]);
        return size;

        double Number(string name)
        {
            var digits = match.Groups[name].Value;
            if (digits.Length == 0) return 0;
            digits = Regex.Replace(digits, @"[,\s](?=\d{3}(?!\d))", "").Replace(',', '.');
            return double.Parse(digits, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>How many nodes are connected to each node.</summary>
    private static Dictionary<string, int> PartSizes(SystemGraph graph)
    {
        var next = graph.Nodes.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!next.ContainsKey(edge.SourceId) || !next.ContainsKey(edge.TargetId)) continue;
            next[edge.SourceId].Add(edge.TargetId);
            next[edge.TargetId].Add(edge.SourceId);
        }

        var sizes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var start in graph.Nodes)
        {
            if (sizes.ContainsKey(start.Id)) continue;
            var part = new List<string> { start.Id };
            var seen = new HashSet<string>(StringComparer.Ordinal) { start.Id };
            for (var i = 0; i < part.Count; i++)
                part.AddRange(next[part[i]].Where(seen.Add));
            foreach (var id in part) sizes[id] = part.Count;
        }

        return sizes;
    }
}
