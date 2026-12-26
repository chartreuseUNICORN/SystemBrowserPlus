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

/// <summary>Electrical one-line options. Ignored by the other disciplines.</summary>
public sealed record OneLineSettings
{
    public LoadDepth Depth { get; init; } = LoadDepth.StopAtPanels;
    public SpareDisplay Spares { get; init; } = SpareDisplay.Show;
}
