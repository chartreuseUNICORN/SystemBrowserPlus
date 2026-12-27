using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Electrical;

/// <summary>
/// Reduces an extracted electrical graph to what a one-line shows. Only power circuits are
/// reduced: on data or fire alarm systems the devices are the point of the diagram.
/// </summary>
public static class OneLineView
{
    /// <summary>Edge metadata written for power circuits only.</summary>
    public const string CircuitIdKey = "CircuitId";

    /// <summary>Metadata holding a <see cref="CircuitKind"/> name on spares and spaces.</summary>
    public const string CircuitKindKey = "CircuitKind";

    /// <summary>
    /// Edge metadata on a summary: how many breakers it stands for. Zero for a note that counts only spaces.
    /// </summary>
    public const string BreakerCountKey = "BreakerCount";

    /// <summary>Whether a line leaves its board through a breaker, lugs or an empty space.</summary>
    public static bool IsPowerWay(SysEdge edge) =>
        edge.Metadata.ContainsKey(CircuitIdKey) || edge.Metadata.ContainsKey(BreakerCountKey);

    /// <summary>Whether a line leads to a spare, a space or the note that counts them.</summary>
    public static bool IsUnusedWay(SysEdge edge) =>
        edge.Metadata.ContainsKey(CircuitKindKey) || edge.InlineComponents.Any(c => c.Kind == NodeKind.CircuitSummary);

    /// <summary>
    /// What the settings show of the graph. When boards are drawn with their breakers, a spare is
    /// named without its rating, which stands beside its breaker, and a board whose circuits are
    /// all left out does not show its unused ways alone.
    /// </summary>
    public static SystemGraph Apply(SystemGraph graph, DisciplineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var view = settings.OneLine;
        var reduced = Apply(graph, view);
        if (reduced.Discipline != Discipline.Electrical || view.Detail != OneLineDetail.Protection
            || !view.ArrangeByCircuit || !settings.UseComponentSymbols)
            return reduced;

        var hidden = new HashSet<string>();
        if (view.Depth == LoadDepth.StopAtPanels)
        {
            var fed = reduced.Edges.Select(e => e.TargetId).ToHashSet();
            foreach (var board in reduced.Edges.GroupBy(e => e.SourceId))
            {
                if (fed.Contains(board.Key) && board.All(IsUnusedWay))
                    hidden.UnionWith(board.Select(e => e.TargetId));
            }
        }

        if (hidden.Count == 0 && !reduced.Nodes.Any(n => UnusedKind(n) is { } kind && n.Name != kind))
            return reduced;

        return reduced with
        {
            Nodes = reduced.Nodes.Where(n => !hidden.Contains(n.Id))
                .Select(n => UnusedKind(n) is { } kind ? n with { Name = kind } : n).ToList(),
            Edges = reduced.Edges.Where(e => !hidden.Contains(e.TargetId)).ToList(),
        };
    }

    public static SystemGraph Apply(SystemGraph graph, OneLineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(settings);

        if (graph.Discipline != Discipline.Electrical)
            return graph;

        var hasOutgoing = graph.Edges.Select(e => e.SourceId).ToHashSet();
        var incoming = graph.Edges.ToLookup(e => e.TargetId);

        var loads = settings.Depth == LoadDepth.EveryCircuit
            ? []
            : graph.Nodes.Where(IsSmallPowerLoad).ToDictionary(n => n.Id);
        var unused = settings.Spares == SpareDisplay.Show
            ? []
            : graph.Nodes.Where(n => UnusedKind(n) is not null).ToDictionary(n => n.Id);

        if (loads.Count == 0 && unused.Count == 0)
            return graph;

        var nodes = graph.Nodes.Where(n => !loads.ContainsKey(n.Id) && !unused.ContainsKey(n.Id)).ToList();
        var edges = graph.Edges.Where(e => !loads.ContainsKey(e.TargetId) && !unused.ContainsKey(e.TargetId)).ToList();

        if (settings.Depth == LoadDepth.GroupLoads)
            AddLoadGroups();
        if (settings.Spares == SpareDisplay.Count)
            AddUnusedCounts();

        return graph with { Nodes = nodes, Edges = edges };

        bool IsSmallPowerLoad(SysNode node) =>
            node.Kind is NodeKind.Terminal or NodeKind.Apparatus
            && node.Id != graph.RootNodeId
            && !hasOutgoing.Contains(node.Id)
            && incoming[node.Id].Any()
            && incoming[node.Id].All(e => e.Metadata.ContainsKey(CircuitIdKey));

        void AddLoadGroups()
        {
            var groups = graph.Edges
                .Where(e => loads.ContainsKey(e.TargetId))
                .GroupBy(e => (Panel: e.SourceId, Category: loads[e.TargetId].Category ?? "Other loads"));

            foreach (var group in groups)
            {
                var members = group.Select(e => loads[e.TargetId]).DistinctBy(n => n.Id).ToList();
                var circuits = group.Select(e => e.Metadata[CircuitIdKey]).Distinct().Count();
                AddSummary($"{group.Key.Panel}_loads_{group.Key.Category}", group.Key.Panel,
                    $"{group.Key.Category}, {Plural(circuits, "circuit")}", members, circuits);
            }
        }

        void AddUnusedCounts()
        {
            foreach (var group in graph.Edges.Where(e => unused.ContainsKey(e.TargetId)).GroupBy(e => e.SourceId))
            {
                var members = group.Select(e => unused[e.TargetId]).DistinctBy(n => n.Id).ToList();
                var spares = members.Count(n => UnusedKind(n) == nameof(CircuitKind.Spare));
                var parts = new List<string>();
                if (spares > 0) parts.Add(Plural(spares, "spare"));
                if (members.Count > spares) parts.Add(Plural(members.Count - spares, "space"));
                AddSummary($"{group.Key}_unused", group.Key, string.Join(", ", parts), members, spares);
            }
        }

        // The members ride on the edge, so clicking it still selects every one of them.
        void AddSummary(string id, string panelId, string name, List<SysNode> members, int breakers)
        {
            nodes.Add(new SysNode
            {
                Id = id,
                ElementId = members[0].ElementId,
                Kind = NodeKind.CircuitSummary,
                Name = name,
            });
            edges.Add(new SysEdge
            {
                SourceId = panelId,
                TargetId = id,
                Kind = EdgeKind.Modeled,
                Metadata = new Dictionary<string, object?> { [BreakerCountKey] = breakers },
                InlineComponents = members.Select((n, i) => new InlineComponent
                {
                    Id = n.Id,
                    ElementId = n.ElementId,
                    Kind = n.Kind,
                    Name = n.Name,
                    T = (i + 1.0) / (members.Count + 1),
                }).ToList(),
            });
        }
    }

    private static string? UnusedKind(SysNode node) =>
        node.Kind == NodeKind.CircuitSummary ? node.Metadata.GetValueOrDefault(CircuitKindKey) as string : null;

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
