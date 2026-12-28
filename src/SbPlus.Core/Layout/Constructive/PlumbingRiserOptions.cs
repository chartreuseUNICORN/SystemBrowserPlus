namespace SbPlus.Core.Layout.Constructive;

/// <summary>Spacing of a <see cref="PlumbingRiserLayout"/>, in diagram units. Boxes are never closer than this.</summary>
public sealed record PlumbingRiserOptions
{
    /// <summary>Smallest height of a floor. A floor with more on it is as high as that needs.</summary>
    public double LevelGap { get; init; } = 100;

    /// <summary>Between components that follow each other along a pipe.</summary>
    public double RunGap { get; init; } = 30;

    /// <summary>Between neighbouring branches, and between a pipe and what stands beside it.</summary>
    public double BranchGap { get; init; } = 14;

    /// <summary>Clear space on a floor: half of it below what stands there, half above. Also used around loose components.</summary>
    public double MinClearance { get; init; } = 24;
}
