using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using SbPlus.Core.Model;
using SbPlus.Core.Selection;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

/// <summary>Finds the systems of the elements selected in Revit. Call it only while Revit calls the add-in.</summary>
public static class SelectedSystems
{
    /// <summary>Stops at the first element with a system, so it is cheap enough to run on every selection.</summary>
    public static bool Any(UIDocument? uidoc) =>
        uidoc is not null && Any(uidoc.Document, uidoc.Selection.GetElementIds());

    public static bool Any(Document doc, IEnumerable<ElementId> elementIds) =>
        elementIds.Any(id => doc.GetElement(id) is { } element && Memberships(element).Any());

    /// <summary>
    /// Family and type of the first component with connectors, in a system or not. Doors and furniture are
    /// families too, but no schematic draws them.
    /// </summary>
    public static (string Family, string? Type)? FirstFamily(Document doc, IEnumerable<ElementId> elementIds) =>
        doc.IsFamilyDocument ? null : elementIds.Select(doc.GetElement).OfType<FamilyInstance>()
            .Where(i => i.Symbol?.Family is not null && ConnectorsOf(i, i) is { IsEmpty: false })
            .Select(i => ((string, string?)?)(i.Symbol.FamilyName, i.Symbol.Name))
            .FirstOrDefault();

    public static SystemChoice? Read(UIDocument uidoc) =>
        SystemChoice.From(uidoc.Selection.GetElementIds()
            .Select(id => uidoc.Document.GetElement(id))
            .Where(element => element is not null)
            .Select(element => Memberships(element).Distinct().ToList()));

    private static IEnumerable<SystemMembership> Memberships(Element element)
    {
        if (element is MEPSystem selected)
            return ToMemberships([selected]);

        // A panel is drawn with what it feeds, not with the panel that feeds it.
        if (element is FamilyInstance instance && Feeds(instance))
            return [new SystemMembership(instance.Id.Value, Discipline.Electrical)];

        return ToMemberships(ConnectedSystems(element));
    }

    private static IEnumerable<SystemMembership> ToMemberships(IEnumerable<MEPSystem> systems)
    {
        foreach (var system in systems)
        {
            switch (system)
            {
                case PipingSystem:
                    yield return new SystemMembership(system.Id.Value, Discipline.Piping);
                    break;
                case MechanicalSystem:
                    yield return new SystemMembership(system.Id.Value, Discipline.Duct);
                    break;
                // The pane lists panels, not circuits. A circuit without a panel cannot be shown.
                case ElectricalSystem circuit when PanelOf(circuit) is { } panel:
                    yield return new SystemMembership(panel.Id.Value, Discipline.Electrical);
                    break;
            }
        }
    }

    private static IEnumerable<MEPSystem> ConnectedSystems(Element element)
    {
        var instance = element as FamilyInstance;

        foreach (var connector in ConnectorIterator.Iterate(ConnectorsOf(element, instance)))
        {
            if (SystemOf(connector) is { } system)
                yield return system;
        }

        // The connectors of a device do not always name its circuits.
        if (instance is not null)
        {
            foreach (var circuit in Circuits(() => instance.MEPModel?.GetElectricalSystems()))
                yield return circuit;
        }
    }

    private static ConnectorSet? ConnectorsOf(Element element, FamilyInstance? instance)
    {
        try
        {
            return element switch
            {
                MEPCurve curve => curve.ConnectorManager?.Connectors,
                FabricationPart part => part.ConnectorManager?.Connectors,
                _ => instance?.MEPModel?.ConnectorManager?.Connectors,
            };
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    /// <summary>Some kinds of connector throw instead of answering that they have no system.</summary>
    private static MEPSystem? SystemOf(Connector connector)
    {
        try { return connector.MEPSystem; }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }

    private static FamilyInstance? PanelOf(ElectricalSystem circuit)
    {
        try { return circuit.BaseEquipment; }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }

    private static bool Feeds(FamilyInstance instance) =>
        Circuits(() => instance.MEPModel?.GetAssignedElectricalSystems()).Count > 0;

    private static IReadOnlyCollection<ElectricalSystem> Circuits(Func<ISet<ElectricalSystem>?> read)
    {
        try { return read()?.ToList() ?? []; }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return []; }
    }
}
