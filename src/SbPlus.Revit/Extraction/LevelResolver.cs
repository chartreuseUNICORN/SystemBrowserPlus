using Autodesk.Revit.DB;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Answers "which building level does this element sit on?" for extraction, and carries the
/// document's level list so the graph can record the grid those answers live on.
///
/// Revit stores an element's level in several different places depending on how the family was
/// authored, so the answer is a probe chain rather than one property, and the chain's outcome is
/// reported alongside the level (see <see cref="LevelSources"/>) — an inferred level and a
/// modelled one are not the same fact. Every read is guarded: nothing here throws, and "we could
/// not tell" is expressed as a null level rather than a failed extraction.
///
/// Equipment on a piping system has a chain of its own (<see cref="AddEquipmentLevel"/>), because
/// the hydronic riser drawing puts it on the floor that chain finds.
///
/// One instance per extraction run: the level collector runs once in the constructor and answers
/// are cached per element id.
/// </summary>
public sealed class LevelResolver
{
    private readonly List<LevelInfo> _levels = [];
    private readonly Dictionary<long, LevelInfo> _levelsById = [];
    private readonly Dictionary<long, (LevelInfo? Level, string? Source)> _cache = [];

    /// <summary>
    /// The document's levels, ascending by <see cref="LevelInfo.Elevation"/>
    /// (Revit's <c>Level.ProjectElevation</c>, feet). Empty when the collector threw.
    /// </summary>
    public IReadOnlyList<LevelInfo> Levels => _levels;

    public LevelResolver(Document doc)
    {
        try
        {
            // FilteredElementCollector is single-shot, so this is built once and reused.
            foreach (var level in new FilteredElementCollector(doc)
                         .OfClass(typeof(Level))
                         .Cast<Level>())
            {
                try
                {
                    var info = new LevelInfo
                    {
                        ElementId = level.Id.Value,
                        Name = level.Name ?? $"Level {level.Id.Value}",
                        // ProjectElevation, not Elevation: the latter is measured from whatever
                        // the Elevation Base parameter points at, so it is not comparable to a
                        // raw XYZ.Z or between levels with different bases.
                        Elevation = level.ProjectElevation,
                    };
                    if (_levelsById.TryAdd(info.ElementId, info))
                        _levels.Add(info);
                }
                catch
                {
                    // One unreadable level must not cost us the rest of the grid.
                }
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("LevelResolver", $"Level collection failed: {ex.GetType().Name}: {ex.Message}");
        }

        _levels.Sort((a, b) =>
        {
            var byElevation = a.Elevation.CompareTo(b.Elevation);
            return byElevation != 0 ? byElevation : a.ElementId.CompareTo(b.ElementId);
        });

        DebugLog.Write("LevelResolver", $"{_levels.Count} level(s): " +
            (_levels.Count > 0
                ? string.Join(", ", _levels.Select(l => $"{l.Name}@{l.Elevation:F2}"))
                : "(none)"));
    }

    /// <summary>
    /// The level <paramref name="element"/> sits on and how it was determined, or
    /// <c>(null, null)</c> when nothing in the chain produced a level of this document.
    /// </summary>
    public (LevelInfo? Level, string? Source) Resolve(Element? element)
    {
        if (element is null || _levels.Count == 0) return (null, null);

        long elementId;
        try { elementId = element.Id.Value; }
        catch { return (null, null); }

        if (_cache.TryGetValue(elementId, out var cached)) return cached;

        var result = ResolveUncached(element);
        _cache[elementId] = result;
        return result;
    }

    /// <summary>
    /// Adds the level metadata keys for <paramref name="element"/> to <paramref name="meta"/>,
    /// creating the dictionary when there is something to record and the caller had none yet.
    /// Returns the dictionary to use (possibly still null, when neither the caller nor the level
    /// chain produced anything) — the null-lazy shape the extractors' <c>BuildMetadata</c> uses.
    /// </summary>
    public Dictionary<string, object?>? AddLevelMetadata(Dictionary<string, object?>? meta, Element? element)
    {
        var (level, source) = Resolve(element);
        if (level is null) return meta;

        meta ??= [];
        Write(meta, level, source);
        return meta;
    }

    /// <summary>
    /// Adds the level of a piece of equipment on a piping system: its own level, or for equipment
    /// placed on a face or a work plane the floor it stands above.
    /// </summary>
    /// <param name="z">Average height of its connections to the system, in feet.</param>
    public void AddEquipmentLevel(Dictionary<string, object?> meta, FamilyInstance equipment, double? z)
    {
        var level = FromLevelId(TryRead(() => equipment.LevelId));
        var source = LevelSources.LevelId;
        if (level is null)
        {
            level = FromParameter(equipment, BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM);
            source = LevelSources.ScheduleOnlyLevelParam;
        }

        if (level is null)
        {
            level = FromParameter(equipment, BuiltInParameter.FAMILY_LEVEL_PARAM);
            source = LevelSources.FamilyLevelParam;
        }

        if (level is null && z is not null)
        {
            // Unlike LevelAtOrBelow: a little tolerance, and no level at all below the lowest one.
            level = _levels.Where(l => l.Elevation <= z + 0.1).MaxBy(l => l.Elevation);
            source = LevelSources.Geometry;
        }

        if (level is not null) Write(meta, level, source);
    }

    private static void Write(Dictionary<string, object?> meta, LevelInfo level, string? source)
    {
        meta[PipeData.Level] = level.Name;
        meta[PipeData.LevelElevation] = level.Elevation;
        if (source is not null)
            meta[PipeData.LevelSource] = source;
    }

    private (LevelInfo?, string?) ResolveUncached(Element element)
    {
        // An MEPCurve's authored level is its reference level; its LevelId agrees in a healthy
        // model but is not the property Revit's UI edits, so the reference level is asked first.
        if (element is MEPCurve curve)
        {
            var byReference = FromLevel(TryRead(() => curve.ReferenceLevel));
            if (byReference is not null) return (byReference, LevelSources.ReferenceLevel);
        }

        var byLevelId = FromLevelId(TryRead(() => element.LevelId));
        if (byLevelId is not null) return (byLevelId, LevelSources.LevelId);

        if (element is FamilyInstance instance)
        {
            foreach (var (parameter, source) in FamilyLevelParameters)
            {
                var byParameter = FromParameter(element, parameter);
                if (byParameter is not null) return (byParameter, source);
            }

            // A face-hosted device (a receptacle on a wall, a diffuser in a ceiling) carries no
            // level of its own; its host does.
            var byHost = FromLevelId(TryRead(() => instance.Host?.LevelId));
            if (byHost is not null) return (byHost, LevelSources.Host);
        }

        var z = FirstConnectorZ(element);
        if (z is not null)
        {
            var byGeometry = LevelAtOrBelow(z.Value);
            if (byGeometry is not null) return (byGeometry, LevelSources.Geometry);
        }

        return (null, null);
    }

    /// <summary>
    /// The instance-level parameters Revit uses depending on how the family was authored, in the
    /// order they are probed. Only reached for a <see cref="FamilyInstance"/>.
    /// </summary>
    private static readonly (BuiltInParameter Parameter, string Source)[] FamilyLevelParameters =
    [
        (BuiltInParameter.FAMILY_LEVEL_PARAM, LevelSources.FamilyLevelParam),
        (BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, LevelSources.ReferenceLevelParam),
        (BuiltInParameter.SCHEDULE_LEVEL_PARAM, LevelSources.ScheduleLevelParam),
        (BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM, LevelSources.ScheduleOnlyLevelParam),
    ];

    /// <summary>
    /// The highest level at or below <paramref name="z"/> — floor-below semantics, which is what
    /// a riser diagram means by "this fixture is on Level 2". Deliberately not
    /// <c>Level.GetNearestLevelId</c>, which snaps to the closest level and so puts a fixture
    /// just under a slab on the floor above. Below the lowest level, the lowest level is used.
    /// </summary>
    private LevelInfo? LevelAtOrBelow(double z)
    {
        LevelInfo? best = null;
        foreach (var level in _levels)
        {
            if (level.Elevation <= z) best = level;
            else break; // _levels is ascending
        }
        return best ?? (_levels.Count > 0 ? _levels[0] : null);
    }

    /// <summary>Z of the element's first physical connector, in feet. Null when it has none.</summary>
    private static double? FirstConnectorZ(Element element)
    {
        try
        {
            var connectors = element switch
            {
                FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
                MEPCurve curve => curve.ConnectorManager?.Connectors,
                _ => null,
            };

            foreach (var connector in ConnectorIterator.Iterate(connectors))
            {
                try
                {
                    if (connector.ConnectorType == ConnectorType.Logical) continue;
                    var origin = connector.Origin;
                    if (origin is not null) return origin.Z;
                }
                catch
                {
                    // Try the next connector.
                }
            }
        }
        catch
        {
            // No connector manager, or it threw; fall through to "no geometry".
        }

        return null;
    }

    private LevelInfo? FromParameter(Element element, BuiltInParameter parameter) =>
        FromLevelId(TryRead(() => element.get_Parameter(parameter)?.AsElementId()));

    private LevelInfo? FromLevelId(ElementId? id)
    {
        if (id is null || id == ElementId.InvalidElementId) return null;
        return _levelsById.TryGetValue(id.Value, out var level) ? level : null;
    }

    private LevelInfo? FromLevel(Level? level)
    {
        if (level is null) return null;
        return FromLevelId(TryRead(() => level.Id));
    }

    private static T? TryRead<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch { return null; }
    }
}
