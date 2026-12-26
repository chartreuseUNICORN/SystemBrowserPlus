namespace SbPlus.Core.Model;

/// <summary>Decides whether a re-extracted graph would draw differently from the one on screen.</summary>
public static class SystemGraphComparer
{
    /// <summary>
    /// True when both graphs hold the same nodes, connections and critical path, in any order.
    /// Edge direction, <c>Metadata</c> and the "Closing" flag are ignored: they depend on Revit's
    /// enumeration order or are refreshed separately (labels), so they are no reason to redraw.
    /// </summary>
    public static bool DrawsTheSame(SystemGraph a, SystemGraph b)
    {
        if (ReferenceEquals(a, b))
            return true;

        return a.Discipline == b.Discipline
            && a.Nodes.Count == b.Nodes.Count
            && a.Edges.Count == b.Edges.Count
            && a.SystemIds.ToHashSet().SetEquals(b.SystemIds)
            && a.Nodes.Select(NodeKey).ToHashSet().SetEquals(b.Nodes.Select(NodeKey))
            && CountEdges(a).OrderBy(e => e.Key).SequenceEqual(CountEdges(b).OrderBy(e => e.Key))
            && SameCriticalPath(a.CriticalPath, b.CriticalPath);
    }

    private static (string, long, NodeKind, string?, string?, NodeRole) NodeKey(SysNode n) =>
        (n.Id, n.ElementId, n.Kind, n.Name, n.Category, n.Role);

    private static Dictionary<(string, string, EdgeKind, string), int> CountEdges(SystemGraph graph)
    {
        var counts = new Dictionary<(string, string, EdgeKind, string), int>();
        foreach (var e in graph.Edges)
        {
            var swap = string.CompareOrdinal(e.SourceId, e.TargetId) > 0;
            var key = (swap ? e.TargetId : e.SourceId, swap ? e.SourceId : e.TargetId, e.Kind, e.ColorHex ?? "");
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        return counts;
    }

    private static bool SameCriticalPath(CriticalPathInfo? a, CriticalPathInfo? b)
    {
        if (a is null || b is null)
            return a is null && b is null;

        return a.ElementSections.Count == b.ElementSections.Count
            && a.ElementIds.ToHashSet().SetEquals(b.ElementIds)
            && a.ElementSections.All(kv =>
                b.ElementSections.TryGetValue(kv.Key, out var sections) && kv.Value.ToHashSet().SetEquals(sections));
    }
}
