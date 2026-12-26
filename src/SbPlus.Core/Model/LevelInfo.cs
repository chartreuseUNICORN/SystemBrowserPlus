namespace SbPlus.Core.Model;

/// <summary>
/// One building level of the source document, recorded on the graph so a layout can place
/// nodes on a level grid without asking Revit anything.
///
/// <see cref="Elevation"/> is Revit's <c>Level.ProjectElevation</c> — the elevation relative
/// to the project origin, in feet — which is directly comparable to a raw <c>XYZ.Z</c>. It is
/// deliberately NOT
/// <c>Level.Elevation</c>, which is measured from whatever the level's Elevation Base
/// parameter points at and so is not comparable across levels.
/// </summary>
public sealed record LevelInfo
{
    /// <summary>Revit <c>ElementId</c> of the level.</summary>
    public required long ElementId { get; init; }

    /// <summary>The level's name, as shown in Revit (e.g. "Level 1").</summary>
    public required string Name { get; init; }

    /// <summary>Project elevation in feet (Revit internal units).</summary>
    public required double Elevation { get; init; }
}
