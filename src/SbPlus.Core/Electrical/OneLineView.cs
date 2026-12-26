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
                    $"{group.Key.Category}, {Plural(circuits, "circuit")}", members);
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
                AddSummary($"{group.Key}_unused", group.Key, string.Join(", ", parts), members);
            }
        }

        // The members ride on the edge, so clicking it still selects every one of them.
        void AddSummary(string id, string panelId, string name, List<SysNode> members)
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
