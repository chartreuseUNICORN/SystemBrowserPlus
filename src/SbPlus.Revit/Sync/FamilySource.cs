using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SbPlus.Core.Model;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

/// <summary>
/// The families of a project for the symbol window. Connectors are read the way extraction reads them,
/// so that a saved link finds its connector in the graph. Nothing it does changes the model.
/// </summary>
internal sealed class FamilySource(UIDocument uidoc) : IFamilySource
{
    /// <summary>Families of these categories are made to be connected, so they are listed unseen.</summary>
    private static readonly HashSet<BuiltInCategory> ConnectedCategories =
    [
        BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_MechanicalControlDevices,
        BuiltInCategory.OST_PlumbingEquipment, BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Sprinklers,
        BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_PipeFitting,
        BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctTerminal,
        BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
        BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices,
        BuiltInCategory.OST_DataDevices, BuiltInCategory.OST_CommunicationDevices, BuiltInCategory.OST_FireAlarmDevices,
        BuiltInCategory.OST_NurseCallDevices, BuiltInCategory.OST_SecurityDevices, BuiltInCategory.OST_TelephoneDevices,
    ];

    /// <summary>Families of these categories sometimes have connectors.</summary>
    private static readonly BuiltInCategory[] MixedCategories =
    [
        BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_FireProtection,
        BuiltInCategory.OST_FoodServiceEquipment, BuiltInCategory.OST_MedicalEquipment, BuiltInCategory.OST_AudioVisualDevices,
    ];

    private readonly Document _doc = uidoc.Document;
    private IReadOnlyList<string>? _families;

    public IReadOnlyList<string> Families => _families ??= Guard(ListFamilies, "Families") ?? [];

    public (string Family, string Type)? Selected => Guard<(string, string)?>(() =>
        uidoc.Selection.GetElementIds().Select(_doc.GetElement).OfType<FamilyInstance>()
            .Where(i => i.Symbol?.Family is not null && Usable(i).Count > 0)
            .Select(i => ((string, string)?)(i.Symbol.Family.Name, i.Symbol.Name))
            .FirstOrDefault(), "Selection");

    /// <summary>
    /// The family's own data does not say whether it has connectors, and opening each family takes
    /// seconds. So the category decides, and in mixed categories one placed component per family.
    /// The price: an unplaced generic model with connectors is not listed, and a family of an MEP
    /// category without connectors is.
    /// </summary>
    private List<string> ListFamilies()
    {
        var names = new HashSet<string>();
        using (var families = new FilteredElementCollector(_doc))
        {
            foreach (var family in families.OfClass(typeof(Family)).Cast<Family>())
            {
                if (family.FamilyCategory is { } category && ConnectedCategories.Contains(category.BuiltInCategory))
                    names.Add(family.Name);
            }
        }

        var seen = new HashSet<ElementId>();
        using (var instances = new FilteredElementCollector(_doc))
        {
            foreach (var instance in instances.OfClass(typeof(FamilyInstance))
                         .WherePasses(new ElementMulticategoryFilter(MixedCategories)).Cast<FamilyInstance>())
            {
                // Types of one family have the same connectors, but one look per type is cheap.
                if (seen.Add(instance.GetTypeId()) && Usable(instance).Count > 0)
                    names.Add(instance.Symbol.Family.Name);
            }
        }

        return names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public FamilyDetails? Read(string family, string? type = null) => Guard(() => ReadFamily(family, type), family);

    private FamilyDetails? ReadFamily(string name, string? typeName)
    {
        // A name can occur in several categories. Prefer the one that is listed.
        using var families = new FilteredElementCollector(_doc);
        var family = families.OfClass(typeof(Family)).Cast<Family>()
            .Where(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.FamilyCategory is { } c && ConnectedCategories.Contains(c.BuiltInCategory))
            .FirstOrDefault();
        if (family is null) return null;

        var types = family.GetFamilySymbolIds().Select(_doc.GetElement).OfType<FamilySymbol>()
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var asked = types.FirstOrDefault(s => s.Name.Equals(typeName, StringComparison.OrdinalIgnoreCase));
        var placed = Placed(family, types);

        if (Connectors() is not { } read) return null;

        var (outline, fill) = family.FamilyCategory is { } category ? ComponentMetadata.ObjectStyles(category) : (null, null);
        return new FamilyDetails(
            family.Name, read.Type, types.Select(s => s.Name).ToList(), read.Connectors, placed.Count, outline, fill);

        // A type that was asked for but is not placed is tried out before a placed one of another type:
        // the window saves links under the type it gets back.
        (string? Type, List<FamilyConnector> Connectors)? Connectors()
        {
            var own = asked is null ? placed.FirstOrDefault() : placed.FirstOrDefault(i => i.GetTypeId() == asked.Id);
            if (own is not null) return (own.Symbol.Name, ReadInstance(own));

            if ((asked ?? types.FirstOrDefault()) is { } symbol
                && Guard(() => ReadTemporary(family, symbol), $"temporary {name}") is { Count: > 0 } tried)
                return (symbol.Name, tried);

            if (placed.FirstOrDefault() is { } other) return (other.Symbol.Name, ReadInstance(other));

            return Guard<(string?, List<FamilyConnector>)?>(() => ReadFamilyDocument(family, asked?.Name), $"document of {name}");
        }
    }

    private List<FamilyInstance> Placed(Family family, List<FamilySymbol> types)
    {
        using var instances = new FilteredElementCollector(_doc);
        instances.OfClass(typeof(FamilyInstance));
        if (family.FamilyCategory is { } category) instances.OfCategoryId(category.Id);

        var typeIds = types.Select(t => t.Id).ToHashSet();
        return instances.Where(e => typeIds.Contains(e.GetTypeId())).Cast<FamilyInstance>().ToList();
    }

    /// <summary>Connectors that a line of a schematic can join; a panel also has a logical one per circuit.</summary>
    private static List<Connector> Usable(FamilyInstance instance) =>
        ConnectorIterator.Iterate(instance.MEPModel?.ConnectorManager?.Connectors)
            .Where(c => c.ConnectorType != ConnectorType.Logical && Usable(c.Domain)).ToList();

    private static bool Usable(Domain domain) => domain is Domain.DomainPiping or Domain.DomainHvac or Domain.DomainElectrical;

    private static List<FamilyConnector> ReadInstance(FamilyInstance instance)
    {
        var result = new List<FamilyConnector>();
        foreach (var connector in Usable(instance))
        {
            if (ConnectorEndpointReader.Read(connector) is not { } end) continue;
            result.Add(new FamilyConnector(
                end.ConnectorId,
                Guard(() => connector.Description, "Connector description"),
                ConnectorEndpointReader.ReadSystem(connector).Classification ?? ConnectorEndpointReader.ReadOwnClassification(connector),
                FlowOf(end.Direction), end.LocalOrigin, end.LocalNormal));
        }

        return result.OrderBy(c => c.Id).ToList();
    }

    /// <summary>
    /// Places a component, reads it and takes it back. The transaction is never committed, so there is
    /// nothing to undo and no change is reported.
    /// </summary>
    private List<FamilyConnector>? ReadTemporary(Family family, FamilySymbol symbol)
    {
        // The others need a host, a line or a view.
        if (family.FamilyPlacementType is not (FamilyPlacementType.OneLevelBased or FamilyPlacementType.WorkPlaneBased)
            || _doc.IsReadOnly || _doc.IsModifiable)
            return null;

        using var levels = new FilteredElementCollector(_doc);
        var level = family.FamilyPlacementType == FamilyPlacementType.OneLevelBased
            ? levels.OfClass(typeof(Level)).FirstElement() as Level
            : null;

        using var quiet = new DialogSilencer(uidoc.Application);
        using var tx = new Transaction(_doc, "Read connectors");
        tx.Start();
        try
        {
            tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true));
            if (!symbol.IsActive)
            {
                symbol.Activate();
                _doc.Regenerate();
            }

            var instance = level is null
                ? _doc.Create.NewFamilyInstance(XYZ.Zero, symbol, StructuralType.NonStructural)
                : _doc.Create.NewFamilyInstance(XYZ.Zero, symbol, level, StructuralType.NonStructural);
            _doc.Regenerate();
            return ReadInstance(instance);
        }
        finally
        {
            tx.RollBack();
        }
    }

    /// <summary>Reads a copy of the family, which does not know the connector ids of the project.</summary>
    private (string?, List<FamilyConnector>)? ReadFamilyDocument(Family family, string? typeName)
    {
        if (!family.IsEditable || family.IsInPlace || _doc.IsModifiable) return null;

        using var quiet = new DialogSilencer(uidoc.Application);
        var copy = _doc.EditFamily(family);
        try
        {
            // Sizes, and with them positions, depend on the type. Rolled back when disposed.
            using var tx = new Transaction(copy, "Read connectors");
            tx.Start();
            tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true));
            var manager = copy.FamilyManager;
            if (typeName is not null && manager.CurrentType?.Name != typeName
                && manager.Types.Cast<FamilyType>().FirstOrDefault(t => t.Name == typeName) is { } type)
            {
                manager.CurrentType = type;
                copy.Regenerate();
            }

            using var elements = new FilteredElementCollector(copy);
            var connectors = elements.OfClass(typeof(ConnectorElement)).Cast<ConnectorElement>()
                .Where(c => Usable(c.Domain))
                .Select(c => new FamilyConnector(
                    FamilyConnector.UnknownId,
                    c.get_Parameter(BuiltInParameter.RBS_CONNECTOR_DESCRIPTION)?.AsString(),
                    ConnectorEndpointReader.SystemName(c.SystemClassification),
                    FlowOf(c),
                    ConnectorEndpointReader.ToVector(c.Origin),
                    ConnectorEndpointReader.ToVector(c.CoordinateSystem?.BasisZ)))
                .ToList();
            var read = manager.CurrentType?.Name;
            tx.RollBack();
            return (string.IsNullOrWhiteSpace(read) ? null : read, connectors);
        }
        finally
        {
            copy.Close(false);
        }
    }

    /// <summary>Not <c>ConnectorElement.Direction</c>: that is the way it faces.</summary>
    private static PortFlow FlowOf(ConnectorElement connector)
    {
        var parameter = connector.get_Parameter(connector.Domain == Domain.DomainPiping
            ? BuiltInParameter.RBS_PIPE_FLOW_DIRECTION_PARAM
            : BuiltInParameter.RBS_DUCT_FLOW_DIRECTION_PARAM);
        return parameter is null ? PortFlow.Any : FlowOf(ConnectorEndpointReader.MapDirection((FlowDirectionType)parameter.AsInteger()));
    }

    /// <summary>Revit's direction is already seen from the component: In flows into it.</summary>
    private static PortFlow FlowOf(FlowDirection direction) => direction switch
    {
        FlowDirection.In => PortFlow.In,
        FlowDirection.Out => PortFlow.Out,
        _ => PortFlow.Any,
    };

    private static T? Guard<T>(Func<T?> read, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            DebugLog.Write("FamilySource", $"{what} not read: {ex.Message}");
            return default;
        }
    }

    /// <summary>Answers Revit's own dialogs with Cancel, or OK where there is no Cancel, while it exists.</summary>
    private sealed class DialogSilencer : IDisposable
    {
        private const int Ok = 1, Cancel = 2;
        private readonly UIApplication _app;

        public DialogSilencer(UIApplication app)
        {
            _app = app;
            _app.DialogBoxShowing += Answer;
        }

        public void Dispose() => _app.DialogBoxShowing -= Answer;

        private static void Answer(object? sender, DialogBoxShowingEventArgs e)
        {
            DebugLog.Write("FamilySource", $"Dialog {e.DialogId} suppressed");
            if (!e.OverrideResult(Cancel)) e.OverrideResult(Ok);
        }
    }
}
