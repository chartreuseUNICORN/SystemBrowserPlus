namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// Spacing rules for <see cref="PlumbingRiserLayout"/>, in diagram units. Every distance is a
/// <b>desired minimum</b>, never a centre-to-centre guarantee: the layout widens a gap when the boxes it separates would
/// otherwise touch, so a wide label never overlaps its neighbour because a constant was tuned
/// for a narrow one. The one exception is <see cref="LevelGap"/>'s row step, which is uniform
/// across the whole drawing — a building level is a straight line, not a per-column choice.
/// </summary>
public sealed record PlumbingRiserOptions
{
    /// <summary>
    /// Desired centre-to-centre vertical step from one building level to the next. Widened
    /// once, for the tallest box in the graph, so every level is still evenly spaced.
    /// </summary>
    public double LevelGap { get; init; } = 120;

    /// <summary>Desired clear horizontal gap between two adjacent riser columns.</summary>
    public double RiserSpacing { get; init; } = 220;

    /// <summary>
    /// Desired horizontal step from one node of a level branch to the next, counted outwards
    /// from the riser column the branch hangs off.
    /// </summary>
    public double BranchSpacing { get; init; } = 60;

    /// <summary>
    /// Desired horizontal step between two nodes of the <b>same</b> riser stack that share a
    /// level (a tee and the riser segment it sits on, say). They stand side by side: the level
    /// grid fixes y exactly, so a same-level pair can never be separated vertically.
    /// </summary>
    public double InlineSpacing { get; init; } = 30;

    /// <summary>
    /// Clear space forced between boxes. Wide enough for lines to pass between two components
    /// and still run straight into both.
    /// </summary>
    public double MinClearance { get; init; } = 24;
}
