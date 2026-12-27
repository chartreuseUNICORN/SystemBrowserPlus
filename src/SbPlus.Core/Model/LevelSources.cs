using SbPlus.Core.Riser;

namespace SbPlus.Core.Model;

/// <summary>
/// The values <see cref="PipeData.LevelSource"/> can take, in the order the resolver tries
/// them. Everything but <see cref="Geometry"/> is a level Revit itself associates with the
/// element; <see cref="Geometry"/> means it was inferred from a connector's Z.
/// </summary>
public static class LevelSources
{
    /// <summary><c>Element.LevelId</c>.</summary>
    public const string LevelId = "LevelId";

    /// <summary><c>MEPCurve.ReferenceLevel</c>.</summary>
    public const string ReferenceLevel = "ReferenceLevel";

    /// <summary><c>BuiltInParameter.FAMILY_LEVEL_PARAM</c>.</summary>
    public const string FamilyLevelParam = "FamilyLevelParam";

    /// <summary><c>BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM</c>.</summary>
    public const string ReferenceLevelParam = "ReferenceLevelParam";

    /// <summary><c>BuiltInParameter.SCHEDULE_LEVEL_PARAM</c>.</summary>
    public const string ScheduleLevelParam = "ScheduleLevelParam";

    /// <summary><c>BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM</c>.</summary>
    public const string ScheduleOnlyLevelParam = "ScheduleOnlyLevelParam";

    /// <summary>The level of the element's host (<c>FamilyInstance.Host</c>).</summary>
    public const string Host = "Host";

    /// <summary>Highest level at or below the first physical connector's Z.</summary>
    public const string Geometry = "Geometry";
}
