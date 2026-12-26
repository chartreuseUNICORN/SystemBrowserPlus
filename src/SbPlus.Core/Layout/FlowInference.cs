using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

/// <summary>
/// Fills in flow direction on edges the model did not report, using continuity: a pipe, fitting,
/// tee or valve cannot have all of its flow entering or all of it leaving, so when every known
/// edge at such a node agrees and exactly one is unknown, the unknown one runs the other way.
/// Never guesses: an edge that continuity does not settle, or that its two ends settle in
/// opposite ways, stays unknown.
/// </summary>
public static class FlowInference
{
    public static SystemGraph Complete(SystemGraph graph)
    {
        var senses = graph.Edges.Select(EdgeFlow.Get).ToArray();
        if (!senses.Contains(FlowSense.Unknown) || senses.All(s => s == FlowSense.Unknown))
            return graph;

        var incident = graph.Nodes.ToDictionary(n => n.Id, _ => new List<int>(), StringComparer.Ordinal);
        for (var i = 0; i < graph.Edges.Count; i++)
        {
            var edge = graph.Edges[i];
            if (edge.SourceId == edge.TargetId) continue;
            if (incident.TryGetValue(edge.SourceId, out var atSource)) atSource.Add(i);
            if (incident.TryGetValue(edge.TargetId, out var atTarget)) atTarget.Add(i);
        }

        // Dead ends (degree 1) are open or capped, so continuity says nothing about them.
        var throughNodes = graph.Nodes
            .Where(n => ConservesFlow(n) && incident[n.Id].Count >= 2)
            .Select(n => n.Id)
            .ToList();

        // Synchronous rounds: all deductions of a round are collected before any is applied, so
        // contradictory ends are detected instead of the first one visited winning.
        while (true)
        {
            var deduced = new Dictionary<int, FlowSense>();
            foreach (var nodeId in throughNodes)
            {
                if (Deduce(graph, senses, incident[nodeId], nodeId) is not { } deduction)
                    continue;

                var (index, sense) = deduction;
                deduced[index] = deduced.TryGetValue(index, out var other) && other != sense
                    ? FlowSense.Unknown
                    : sense;
            }

            var changed = false;
            foreach (var (index, sense) in deduced)
            {
                if (sense == FlowSense.Unknown) continue;
                senses[index] = sense;
                changed = true;
            }

            if (!changed) break;
        }

        return graph with
        {
            Edges = graph.Edges.Select((e, i) => EdgeFlow.With(e, senses[i])).ToList(),
        };
    }

    private static bool ConservesFlow(SysNode node) =>
        node.Role == NodeRole.None
        && node.Kind is NodeKind.Segment or NodeKind.InlineComponent or NodeKind.Junction or NodeKind.Apparatus;

    private static (int Index, FlowSense Sense)? Deduce(
        SystemGraph graph, FlowSense[] senses, List<int> edges, string nodeId)
    {
        var unknown = -1;
        bool entering = false, leaving = false;

        foreach (var index in edges)
        {
            var sense = senses[index];
            if (sense == FlowSense.Unknown)
            {
                if (unknown >= 0) return null;
                unknown = index;
                continue;
            }

            var isTarget = graph.Edges[index].TargetId == nodeId;
            if (isTarget == (sense == FlowSense.Forward)) entering = true;
            else leaving = true;
        }

        if (unknown < 0 || entering == leaving) return null;

        // Everything known enters, so the unknown edge must leave (and vice versa).
        var unknownIsTarget = graph.Edges[unknown].TargetId == nodeId;
        return (unknown, unknownIsTarget == leaving ? FlowSense.Forward : FlowSense.Reverse);
    }
}
