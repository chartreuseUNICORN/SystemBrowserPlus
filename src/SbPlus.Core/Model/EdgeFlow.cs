namespace SbPlus.Core.Model;

/// <summary>Direction of real flow relative to an edge's own Source → Target orientation.</summary>
public enum FlowSense
{
    Unknown,
    /// <summary>Flow runs Source → Target.</summary>
    Forward,
    /// <summary>Flow runs Target → Source.</summary>
    Reverse,
}

/// <summary>
/// Reads and writes flow direction on <see cref="SysEdge.Metadata"/>. Edge orientation is a layout
/// concern (extractors point every edge away from the root), so it says nothing about flow: on a
/// return system the two are usually opposed. The real direction is carried separately under
/// <see cref="Key"/>: <c>true</c> = reversed, <c>false</c> = known forward, absent = unknown.
/// </summary>
public static class EdgeFlow
{
    public const string Key = "FlowReversed";

    public static FlowSense Get(SysEdge edge) =>
        edge.Metadata.TryGetValue(Key, out var value) && value is bool reversed
            ? reversed ? FlowSense.Reverse : FlowSense.Forward
            : FlowSense.Unknown;

    public static SysEdge With(SysEdge edge, FlowSense sense)
    {
        var metadata = edge.Metadata.ToDictionary(m => m.Key, m => m.Value);
        Write(metadata, sense);
        return edge with { Metadata = metadata };
    }

    public static void Write(IDictionary<string, object?> metadata, FlowSense sense)
    {
        if (sense == FlowSense.Unknown)
            metadata.Remove(Key);
        else
            metadata[Key] = sense == FlowSense.Reverse;
    }

    public static FlowSense Invert(FlowSense sense) => sense switch
    {
        FlowSense.Forward => FlowSense.Reverse,
        FlowSense.Reverse => FlowSense.Forward,
        _ => FlowSense.Unknown,
    };
}
