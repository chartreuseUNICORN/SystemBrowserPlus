using SbPlus.Core.Electrical;
using SbPlus.Core.Riser;
using SbPlus.Core.Serialization;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Model;

/// <summary>Decides whether a re-extracted graph would draw differently from the one on screen.</summary>
public static class SystemGraphComparer
{
    /// <summary>Written by the electrical extractor; one-lines are ordered by it.</summary>
    private const string CircuitNumberKey = "CircuitNumber";

    /// <summary>
    /// True when both graphs hold the same nodes, connections, flow directions and critical path, in any order.
    /// The way an edge is stored, the "Closing" flag and other <c>Metadata</c> are ignored: they depend on
    /// Revit's enumeration order or are refreshed separately (labels), so they are no reason to redraw.
    /// The exceptions are what a symbol is chosen from, the circuit of an edge and the level of a node, which
    /// decide the drawing. Electrical edges always run from the board to what it feeds, so there the way counts.
    /// </summary>
    public static bool DrawsTheSame(SystemGraph a, SystemGraph b)
    {
        if (ReferenceEquals(a, b))
            return true;

        return a.Discipline == b.Discipline
            && a.Nodes.Count == b.Nodes.Count
            && a.Edges.Count == b.Edges.Count
            && a.Classifications.ToHashSet().SetEquals(b.Classifications)
            && a.Levels.Select(LevelKey).ToHashSet().SetEquals(b.Levels.Select(LevelKey))
            && a.SystemIds.ToHashSet().SetEquals(b.SystemIds)
            && a.Nodes.Select(NodeKey).ToHashSet().SetEquals(b.Nodes.Select(NodeKey))
            && CountEdges(a).OrderBy(e => e.Key).SequenceEqual(CountEdges(b).OrderBy(e => e.Key))
            && SameCriticalPath(a.CriticalPath, b.CriticalPath);
    }

    /// <summary>
    /// The new graph for a drawing that stays as it is, or null when it has to be drawn again. It keeps the
    /// root the drawing was made with, because extraction can start elsewhere each time and a root ends a run:
    /// with another one, a drawn line would no longer be found, or only one of two parallel runs.
    /// </summary>
    public static SystemGraph? Refresh(SystemGraph drawn, SystemGraph fresh) =>
        !DrawsTheSame(drawn, fresh) ? null
        : drawn.RootNodeId == fresh.RootNodeId ? fresh
        : fresh with { RootNodeId = drawn.RootNodeId };

    private static (string, long, NodeKind, string?, string?, NodeRole, string?, string?, string?, string?, string?) NodeKey(SysNode n) =>
        (n.Id, n.ElementId, n.Kind, n.Name, n.Category, n.Role, Text(n.Metadata, SymbolResolver.FamilyKey),
            Text(n.Metadata, SymbolResolver.PartTypeKey), Text(n.Metadata, SymbolResolver.TypeImageKey),
            Text(n.Metadata, PipeData.Level), Text(n.Metadata, PipeData.LevelElevation));

    private static (string, double) LevelKey(LevelInfo level) => (level.Name, level.Elevation);

    private static string? Text(IReadOnlyDictionary<string, object?> metadata, string key) =>
        metadata.TryGetValue(key, out var value) ? NumberText.Of(value) : null;

    private static Dictionary<(string, string, EdgeKind, string, FlowSense, string, string), int> CountEdges(SystemGraph graph)
    {
        var counts = new Dictionary<(string, string, EdgeKind, string, FlowSense, string, string), int>();
        foreach (var e in graph.Edges)
        {
            var swap = graph.Discipline != Discipline.Electrical && string.CompareOrdinal(e.SourceId, e.TargetId) > 0;
            var key = (swap ? e.TargetId : e.SourceId, swap ? e.SourceId : e.TargetId, e.Kind, e.ColorHex ?? "",
                swap ? EdgeFlow.Invert(EdgeFlow.Get(e)) : EdgeFlow.Get(e),
                Text(e.Metadata, OneLineView.CircuitIdKey) ?? "", Text(e.Metadata, CircuitNumberKey) ?? "");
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
