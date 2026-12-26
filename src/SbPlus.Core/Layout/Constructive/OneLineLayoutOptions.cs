using SbPlus.Core.Settings;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>Spacing and ordering rules for <see cref="OneLineLayout"/>, in diagram units.</summary>
public sealed record OneLineLayoutOptions
{
    /// <summary>Clear horizontal gap between two neighbours below the same board.</summary>
    public double SlotSpacing { get; init; } = 60;

    /// <summary>Added to <see cref="SlotSpacing"/> beside a board that fans out below.</summary>
    public double SubtreeGap { get; init; } = 40;

    /// <summary>Clear horizontal gap between separate sources, and before the unconnected nodes.</summary>
    public double RootGap { get; init; } = 120;

    /// <summary>Smallest vertical distance between the centres of two rows.</summary>
    public double RowSpacing { get; init; } = 70;

    /// <summary>Clear vertical gap that is always kept, however tall the boxes are.</summary>
    public double MinClearance { get; init; } = 24;

    public SlotOrder SlotOrder { get; init; } = SlotOrder.Numeric;
}
