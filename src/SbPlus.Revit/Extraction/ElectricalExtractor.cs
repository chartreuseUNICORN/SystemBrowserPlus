using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using SbPlus.Core.Electrical;
using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

public sealed class ElectricalExtractor : ISystemExtractor
{
    // roles is accepted for the ISystemExtractor contract; hydronic roles have no
    // meaning for electrical circuits, so it is ignored.
    public SystemGraph Extract(MEPSystem system, Document doc, IReadOnlyDictionary<long, NodeRole>? roles = null)
    {
        ComponentMetadata.ForgetColors();
        if (system is not ElectricalSystem elecSys)
        {
            DebugLog.Write("ElecExtractor", $"System {system.Id.Value} is not ElectricalSystem");
            return new SystemGraphBuilder()
                .SetSystemType(system.Name ?? "Unnamed", Discipline.Electrical)
                .Build();
        }

        var typeName = elecSys.SystemType.ToString();
        var builder = new SystemGraphBuilder();
        builder.SetSystemType(typeName, Discipline.Electrical);
        builder.AddSystemId(system.Id.Value);

        DebugLog.Write("ElecExtractor",
            $"System '{system.Name}' (Id:{system.Id.Value}), type={typeName}, panel={elecSys.BaseEquipment?.Name ?? "(none)"}");

        var panel = elecSys.BaseEquipment;
        if (panel is null)
        {
            DebugLog.Write("ElecExtractor", "No panel assigned — extracting circuit elements only");
            ExtractCircuitElements(elecSys, builder, "unassigned");
            return builder.Build();
        }

        var circuitsByPanel = BuildCircuitsByPanel(doc);
        ElectricalGraphAssembler.Assemble(builder, panel.Id.Value, circuitsByPanel,
            id => Describe(doc, id, circuitsByPanel));

        var graph = builder.Build();
        DebugLog.Write("ElecExtractor",
            $"Extraction complete: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges");
        return graph;
    }

    private static ElectricalElement? Describe(
        Document doc, long id, Dictionary<long, List<CircuitRecord>> circuitsByPanel)
    {
        var element = doc.GetElement(new ElementId(id));
        if (element is null) return null;

        if (circuitsByPanel.TryGetValue(id, out var circuits))
            return new ElectricalElement(NodeKind.Panel, element.Name, element.Category?.Name,
                BuildPanelMetadata(element, circuits));

        var kind = ClassifyElectricalElement(element);
        return new ElectricalElement(kind, element.Name, element.Category?.Name,
            BuildElementMetadata(element, kind));
    }

    private void ExtractCircuitElements(
        ElectricalSystem circuit,
        SystemGraphBuilder builder,
        string parentNodeId)
    {
        var circuitNodeId = $"circuit_{circuit.Id.Value}";
        var meta = new Dictionary<string, object?>();
        try { meta["CircuitNumber"] = circuit.CircuitNumber; } catch { }
        try { meta["Voltage"] = circuit.Voltage; } catch { }

        string circuitLabel;
        try { circuitLabel = circuit.Name ?? $"Circuit {circuit.CircuitNumber}"; }
        catch { circuitLabel = $"Circuit {circuit.Id.Value}"; }

        builder.AddNode(circuitNodeId, circuit.Id.Value, NodeKind.Equipment,
            circuitLabel, "Electrical Circuit", meta.Count > 0 ? meta : null);
        builder.SetRootNodeId(circuitNodeId);

        foreach (Element element in circuit.Elements)
        {
            if (element is null) continue;
            var elemId = element.Id.Value;
            var elemNodeId = $"elem_{elemId}";
            var kind = ClassifyElectricalElement(element);

            builder.AddNode(elemNodeId, elemId, kind,
                element.Name, element.Category?.Name, BuildElementMetadata(element, kind));
            builder.AddEdge(circuitNodeId, elemNodeId, EdgeKind.Modeled);
        }
    }

    private static Dictionary<long, List<CircuitRecord>> BuildCircuitsByPanel(Document doc)
    {
        var result = new Dictionary<long, List<CircuitRecord>>();
        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            FamilyInstance? panel;
            try { panel = es.BaseEquipment; }
            catch { continue; }
            if (panel is null) continue;
            var panelId = panel.Id.Value;
            if (!result.TryGetValue(panelId, out var list))
            {
                list = [];
                result[panelId] = list;
            }
            list.Add(ReadCircuit(es));
        }
        return result;
    }

    private static CircuitRecord ReadCircuit(ElectricalSystem circuit)
    {
        var kind = CircuitKind.Circuit;
        try
        {
            kind = circuit.CircuitType switch
            {
                CircuitType.Spare => CircuitKind.Spare,
                CircuitType.Space => CircuitKind.Space,
                _ => CircuitKind.Circuit,
            };
        }
        catch { /* not available on every system type */ }

        var metadata = BuildCircuitEdgeMetadata(circuit);
        var elementIds = new List<long>();
        if (kind == CircuitKind.Circuit)
        {
            foreach (Element element in circuit.Elements)
            {
                if (element is not null)
                    elementIds.Add(element.Id.Value);
            }
        }

        var rating = kind == CircuitKind.Spare ? metadata?.GetValueOrDefault("Rating") as string : null;
        return new CircuitRecord
        {
            Id = circuit.Id.Value,
            Kind = kind,
            Label = rating is null ? null : $"Spare, {rating}",
            ElementIds = elementIds,
            Metadata = metadata,
        };
    }

    private static NodeKind ClassifyElectricalElement(Element element)
    {
        var cat = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return cat switch
        {
            BuiltInCategory.OST_ElectricalEquipment => NodeKind.Equipment,
            BuiltInCategory.OST_MechanicalEquipment => NodeKind.Equipment,
            BuiltInCategory.OST_LightingFixtures => NodeKind.Terminal,
            BuiltInCategory.OST_ElectricalFixtures => NodeKind.Terminal,
            BuiltInCategory.OST_LightingDevices => NodeKind.Terminal,
            BuiltInCategory.OST_Sprinklers => NodeKind.Terminal,
            BuiltInCategory.OST_FireAlarmDevices => NodeKind.Terminal,
            BuiltInCategory.OST_DataDevices => NodeKind.Terminal,
            BuiltInCategory.OST_TelephoneDevices => NodeKind.Terminal,
            BuiltInCategory.OST_NurseCallDevices => NodeKind.Terminal,
            BuiltInCategory.OST_SecurityDevices => NodeKind.Terminal,
            BuiltInCategory.OST_CommunicationDevices => NodeKind.Terminal,
            BuiltInCategory.OST_MechanicalControlDevices => NodeKind.Terminal,
            _ => NodeKind.Apparatus,
        };
    }

    private static Dictionary<string, object?>? BuildCircuitEdgeMetadata(ElectricalSystem circuit)
    {
        try
        {
            if (circuit.SystemType != ElectricalSystemType.PowerCircuit)
                return null;
        }
        catch { return null; }

        var meta = new Dictionary<string, object?>
        {
            [OneLineView.CircuitIdKey] = circuit.Id.Value,
            ["CircuitNumber"] = circuit.CircuitNumber,
        };

        try
        {
            var voltageParam = circuit.get_Parameter(BuiltInParameter.RBS_ELEC_VOLTAGE);
            if (voltageParam is not null)
                meta["Voltage"] = voltageParam.AsValueString();
        }
        catch { /* parameter may not be available */ }

        try
        {
            var currentParam = circuit.get_Parameter(BuiltInParameter.RBS_ELEC_APPARENT_CURRENT_PARAM);
            if (currentParam is not null)
                meta["Current"] = currentParam.AsValueString();
        }
        catch { /* parameter may not be available */ }

        AddParameter(meta, "Rating", circuit, BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM);
        AddParameter(meta, "Frame", circuit, BuiltInParameter.RBS_ELEC_CIRCUIT_FRAME_PARAM);
        AddParameter(meta, "Poles", circuit, BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES);

        try
        {
            meta["ConnectionType"] = circuit.CircuitConnectionType.ToString();
        }
        catch { /* only meaningful for panel-to-panel feeds */ }

        if (WireSizeOf(circuit) is { } wireSize)
            meta["WireSize"] = wireSize;

        return meta;
    }

    /// <summary>The circuit's wire or cable size as text, or null when it has none.</summary>
    internal static string? WireSizeOf(ElectricalSystem circuit)
    {
        try
        {
#if REVIT2026_OR_GREATER
            // Revit 2026 replaced wire sizes with cable sizes, and WireSizeString is obsolete.
            var wireSize = circuit.CableSize is { } id && id != ElementId.InvalidElementId
                ? CableSize.GetCableSize(circuit.Document, id)?.Name
                : null;
#else
            var wireSize = circuit.WireSizeString;
#endif
            return string.IsNullOrEmpty(wireSize) ? null : wireSize;
        }
        catch
        {
            // A wire type may not be assigned.
            return null;
        }
    }

    private static Dictionary<string, object?>? BuildPanelMetadata(
        Element panel,
        List<CircuitRecord> circuits)
    {
        var meta = new Dictionary<string, object?>();
        var mark = panel.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        if (mark is not null) meta["Mark"] = mark;

        meta["CircuitCount"] = circuits.Count(c => c.Kind == CircuitKind.Circuit);

        AddParameter(meta, "MainsType", panel, BuiltInParameter.RBS_ELEC_PANEL_MAINSTYPE_PARAM);
        AddParameter(meta, "MainBreakerRating", panel, BuiltInParameter.RBS_ELEC_PANEL_MCB_RATING_PARAM);
        AddParameter(meta, "Mains", panel, BuiltInParameter.RBS_ELEC_MAINS);
        AddParameter(meta, "ShortCircuitRating", panel, BuiltInParameter.RBS_ELEC_SHORT_CIRCUIT_RATING);

        // Transformers and transfer switches have circuits of their own too; the family tells them from panels.
        return ComponentMetadata.AddTo(meta, panel);
    }

    /// <summary>Adds the parameter's display text, or nothing when it is absent or blank.</summary>
    private static void AddParameter(
        Dictionary<string, object?> meta, string key, Element element, BuiltInParameter id)
    {
        var parameter = element.get_Parameter(id);
        var text = parameter?.AsValueString() ?? parameter?.AsString();
        if (!string.IsNullOrWhiteSpace(text))
            meta[key] = text;
    }

    private static Dictionary<string, object?>? BuildElementMetadata(Element element, NodeKind kind)
    {
        Dictionary<string, object?>? meta = null;

        if (kind is NodeKind.Equipment or NodeKind.Apparatus)
        {
            var mark = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
            if (mark is not null)
            {
                meta ??= new();
                meta["Mark"] = mark;
            }
        }

        return ComponentMetadata.AddTo(meta, element);
    }
}
