namespace SbPlus.Core.Settings;

/// <summary>How far below the panels a one-line is drawn.</summary>
public enum LoadDepth
{
    /// <summary>Panels, transformers and other equipment only.</summary>
    StopAtPanels,

    /// <summary>One node per panel and load category, with its circuit count.</summary>
    GroupLoads,

    EveryCircuit,
}

public enum SpareDisplay
{
    Show,

    /// <summary>One note per panel, such as "3 spares, 2 spaces".</summary>
    Count,

    Hide,
}

/// <summary>The order circuits are drawn in below a board, left to right.</summary>
public enum SlotOrder
{
    /// <summary>1, 2, 3, 4.</summary>
    Numeric,

    /// <summary>1, 3, 2, 4: the odd circuits, then the even ones, like the columns of a panel schedule.</summary>
    OddEven,
}

/// <summary>Electrical one-line options. Ignored by the other disciplines.</summary>
public sealed record OneLineSettings
{
    public LoadDepth Depth { get; init; } = LoadDepth.StopAtPanels;
    public SpareDisplay Spares { get; init; } = SpareDisplay.Show;

    /// <summary>
    /// When true, boards are centred over what they feed with their circuits in
    /// <see cref="SlotOrder"/>; when false the graph uses <see cref="DisciplineSettings.Layout"/>.
    /// Needs <see cref="DisciplineSettings.UseComponentSymbols"/>.
    /// </summary>
    public bool ArrangeByCircuit { get; init; } = true;

    public SlotOrder SlotOrder { get; init; } = SlotOrder.Numeric;
}
