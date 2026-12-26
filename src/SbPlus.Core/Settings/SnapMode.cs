namespace SbPlus.Core.Settings;

/// <summary>Where a line may meet a component.</summary>
public enum SnapMode
{
    /// <summary>
    /// The symbol's own connection points (valve ends, pump suction/discharge). Components
    /// without fixed points, such as equipment boxes, share each side out evenly.
    /// </summary>
    ConnectionPoints,

    /// <summary>The midpoint of the side that faces the neighbour; lines may share a point.</summary>
    SideCenters,

    /// <summary>Anywhere along the facing side, wherever gives the straightest line.</summary>
    AnywhereOnSide,
}
