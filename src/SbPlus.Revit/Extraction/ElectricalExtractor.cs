using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

public sealed class ElectricalExtractor : ISystemExtractor
{
    // roles is accepted for the ISystemExtractor contract; hydronic roles have no
    // meaning for electrical circuits, so it is ignored.
    public SystemGraph Extract(MEPSystem system, Document doc, IReadOnlyDictionary<long, NodeRole>? roles = null)
    {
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
        var visited = new HashSet<long>();
        var panelId = panel.Id.Value;

        builder.SetRootNodeId($"elem_{panelId}");
        ExtractFromPanel(doc, panelId, builder, visited, circuitsByPanel);

        DebugLog.Write("ElecExtractor",
            $"Extraction complete: {visited.Count} elements visited");
        return builder.Build();
    }

    private void ExtractFromPanel(
        Document doc,
        long panelId,
        SystemGraphBuilder builder,
        HashSet<long> visited,
        Dictionary<long, List<ElectricalSystem>> circuitsByPanel)
    {
        if (!visited.Add(panelId)) return;

        var panel = doc.GetElement(new ElementId(panelId));
        if (panel is null) return;

        var panelNodeId = $"elem_{panelId}";
        builder.AddNode(panelNodeId, panelId, NodeKind.Panel,
            panel.Name, panel.Category?.Name, BuildPanelMetadata(panel, circuitsByPanel));

        if (!circuitsByPanel.TryGetValue(panelId, out var circuits))
            return;

        foreach (var circuit in circuits)
        {
            builder.AddSystemId(circuit.Id.Value);
            var edgeMeta = BuildCircuitEdgeMetadata(circuit);

            var chainElements = new List<(long Id, Element Element)>();

            foreach (Element element in circuit.Elements)
            {
                if (element is null) continue;
                var elemId = element.Id.Value;

                if (circuitsByPanel.ContainsKey(elemId))
                {
                    var isNew = !visited.Contains(elemId);
                    ExtractFromPanel(doc, elemId, builder, visited, circuitsByPanel);
                    if (isNew)
                        builder.AddEdge(panelNodeId, $"elem_{elemId}", EdgeKind.Modeled, null, edgeMeta);
                }
                else
                {
                    chainElements.Add((elemId, element));
                }
            }

            var prevNodeId = panelNodeId;
            foreach (var (elemId, element) in chainElements)
            {
                if (!visited.Add(elemId)) continue;
                var elemNodeId = $"elem_{elemId}";
                var kind = ClassifyElectricalElement(element);
                var meta = BuildElementMetadata(element, kind);
                builder.AddNode(elemNodeId, elemId, kind,
                    element.Name, element.Category?.Name, meta);
                builder.AddEdge(prevNodeId, elemNodeId, EdgeKind.Modeled, null, edgeMeta);
                prevNodeId = elemNodeId;
            }
        }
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

    private static Dictionary<long, List<ElectricalSystem>> BuildCircuitsByPanel(Document doc)
    {
        var result = new Dictionary<long, List<ElectricalSystem>>();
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
            list.Add(es);
        }
        return result;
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
            ["CircuitId"] = circuit.Id.Value,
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

        try
        {
            var wireSize = circuit.WireSizeString;
            if (!string.IsNullOrEmpty(wireSize))
                meta["WireSize"] = wireSize;
        }
        catch { /* wire type may not be assigned */ }

        return meta;
    }

    private static Dictionary<string, object?>? BuildPanelMetadata(
        Element panel,
        Dictionary<long, List<ElectricalSystem>> circuitsByPanel)
    {
        var meta = new Dictionary<string, object?>();
        var mark = panel.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        if (mark is not null) meta["Mark"] = mark;

        if (circuitsByPanel.TryGetValue(panel.Id.Value, out var circuits))
            meta["CircuitCount"] = circuits.Count;

        return meta.Count > 0 ? meta : null;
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

        return meta;
    }
}
