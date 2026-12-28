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
    private static readonly Regex Heats = new("heater|boiler|tower|chiller|humidif", RegexOptions.IgnoreCase);
    private static readonly Regex SizeText = new(@"(?<whole>\d+(?:[.,]\d+)?)(?!\s*/)(?:[ -]+(?<top>\d+)/(?<bottom>\d+))?|(?<top>\d+)/(?<bottom>\d+)");

    /// <summary>Null when nothing in the graph says more than its own root does.</summary>
    public static string? Find(SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        bool Is(string kind) => graph.Classifications.Any(c => c?.StartsWith(kind, StringComparison.OrdinalIgnoreCase) == true);
        var isDrain = Is("Sanitary");
        var isVent = !isDrain && Is("Vent");
        var isColdWater = !isDrain && !isVent && Is("DomesticCold");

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

        // In the largest part, and there what flow tells before what the shape tells. Equipment stands
        // where a supply starts; a drain can start at a pit and a vent at a roof cap, but not at whatever
        // connects above it. A main is larger than a stub that was left open.
        var reach = PartSizes(graph);
        var part = ends.Max(n => reach[n.Id]);
        ends = ends.Where(n => reach[n.Id] == part).ToList();
        var outermost = ends.Min(n => FromEnd(Height(n)));
        return ends
            .OrderByDescending(Flows)
            .ThenByDescending(n => IsSource(n) && (!isDrain && !isVent || FromEnd(Height(n)) <= outermost))
            .ThenByDescending(PipeSize)
            .ThenBy(n => FromEnd(Height(n)))
            .ThenBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .First().Id;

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
            // Cold water is made hot, or into steam, by what it feeds.
            && !(isColdWater && lines[node.Id].All(f => f == FlowSense.Unknown)
                && Heats.IsMatch($"{node.Name} {node.Metadata.GetValueOrDefault(SymbolResolver.FamilyKey)}"));
    }

    /// <summary>The graph with its root where the drawing should start, or as it is when that is not known.</summary>
    public static SystemGraph Apply(SystemGraph graph) =>
        Find(graph) is { } start && start != graph.RootNodeId ? graph with { RootNodeId = start } : graph;

    private static double? Height(SysNode node) => PipeData.Number(node.Metadata, PipeData.Z) ?? PipeData.Number(node.Metadata, PipeData.LevelElevation);

    /// <summary>The first number in the size of a pipe, such as 1 1/2"; every pipe of a model has the same unit.</summary>
    private static double PipeSize(SysNode node)
    {
        if (PipeData.Text(node.Metadata, PipeData.Size) is not { } text) return 0;
        var match = SizeText.Match(text);
        return Part("whole") + (match.Groups["bottom"].Success ? Part("top") / Math.Max(1, Part("bottom")) : 0);

        double Part(string name) => match.Groups[name].Success
            ? double.Parse(match.Groups[name].Value.Replace(',', '.'), CultureInfo.InvariantCulture)
            : 0;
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
