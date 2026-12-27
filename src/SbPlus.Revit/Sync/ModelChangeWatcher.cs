using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace SbPlus.Revit.Sync;

/// <summary>The parts of a Revit change that could affect a schematic.</summary>
public sealed record ModelChange(
    IReadOnlyCollection<long> ChangedIds,
    IReadOnlyCollection<long> DeletedIds,
    bool AddedMepElements,
    bool AddedSystems);

/// <summary>
/// Reads <see cref="DocumentChangedEventArgs"/>, which Revit raises on commit, undo and redo.
/// The event is read-only, so this only collects ids; re-extraction goes through an ExternalEvent.
/// </summary>
public static class ModelChangeWatcher
{
    private static readonly ElementFilter MepElements = new ElementMulticategoryFilter(new List<BuiltInCategory>
    {
        BuiltInCategory.OST_PipeCurves,
        BuiltInCategory.OST_PipeFitting,
        BuiltInCategory.OST_PipeAccessory,
        BuiltInCategory.OST_FlexPipeCurves,
        BuiltInCategory.OST_PlumbingFixtures,
        BuiltInCategory.OST_Sprinklers,
        BuiltInCategory.OST_DuctCurves,
        BuiltInCategory.OST_DuctFitting,
        BuiltInCategory.OST_DuctAccessory,
        BuiltInCategory.OST_FlexDuctCurves,
        BuiltInCategory.OST_DuctTerminal,
        BuiltInCategory.OST_MechanicalEquipment,
    });

    private static readonly ElementFilter Systems = new ElementMulticategoryFilter(new List<BuiltInCategory>
    {
        BuiltInCategory.OST_PipingSystem,
        BuiltInCategory.OST_DuctSystem,
        BuiltInCategory.OST_ElectricalCircuit,
    });

    public static ModelChange Read(DocumentChangedEventArgs e) => new(
        e.GetModifiedElementIds().Select(id => id.Value).ToHashSet(),
        e.GetDeletedElementIds().Select(id => id.Value).ToHashSet(),
        e.GetAddedElementIds(MepElements).Count > 0,
        e.GetAddedElementIds(Systems).Count > 0);
}
