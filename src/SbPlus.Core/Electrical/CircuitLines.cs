using SbPlus.Core.Model;

namespace SbPlus.Core.Electrical;

/// <summary>Finds the circuits that a line of the one-line stands for.</summary>
public static class CircuitLines
{
    /// <summary>
    /// The extracted edges behind a drawn one, each a panel and something on one of its circuits.
    /// A line to a summary, such as "Lighting Fixtures, 4 circuits", stands for all of its members.
    /// </summary>
    public static IReadOnlyList<SysEdge> Behind(SystemGraph source, SysEdge drawn)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(drawn);

        if (drawn.InlineComponents.Count == 0)
            return [drawn];

        var members = drawn.InlineComponents.Select(c => c.Id).ToHashSet();
        return source.Edges.Where(e => e.SourceId == drawn.SourceId && members.Contains(e.TargetId)).ToList();
    }
}
