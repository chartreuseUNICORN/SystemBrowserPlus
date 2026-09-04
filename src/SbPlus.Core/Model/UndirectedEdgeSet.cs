namespace SbPlus.Core.Model;

/// <summary>
/// Tracks node-id pairs without regard to direction, so a graph traversal can
/// tell whether an edge between two nodes has already been recorded (in either
/// direction) before adding a "closing" edge for a loop.
/// </summary>
public sealed class UndirectedEdgeSet
{
    private readonly HashSet<(string Low, string High)> _pairs = [];

    /// <summary>Number of distinct undirected pairs recorded.</summary>
    public int Count => _pairs.Count;

    /// <summary>
    /// Records the pair. Returns true if it was new, false if the same pair
    /// (in either order) was already present.
    /// </summary>
    public bool TryAdd(string a, string b) => _pairs.Add(Normalize(a, b));

    /// <summary>True if the pair (in either order) has already been recorded.</summary>
    public bool Contains(string a, string b) => _pairs.Contains(Normalize(a, b));

    private static (string, string) Normalize(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    }
}
