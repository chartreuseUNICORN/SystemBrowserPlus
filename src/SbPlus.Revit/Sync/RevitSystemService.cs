using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Revit.App;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

public static class RevitSystemService
{
    public static List<SystemInfo> EnumerateSystems(Document doc)
    {
        DebugLog.Write("Service", $"EnumerateSystems: doc={doc.Title}");
        var systems = new List<SystemInfo>();

        var pipingCount = 0;
        foreach (var ps in new FilteredElementCollector(doc)
                     .OfClass(typeof(PipingSystem))
                     .Cast<PipingSystem>())
        {
            var typeName = GetMepSystemTypeName(ps, doc);
            systems.Add(new SystemInfo(ps.Id.Value, ps.Name ?? "Unnamed", typeName, Discipline.Piping));
            pipingCount++;
        }

        var mechCount = 0;
        foreach (var ms in new FilteredElementCollector(doc)
                     .OfClass(typeof(MechanicalSystem))
                     .Cast<MechanicalSystem>())
        {
            var typeName = GetMepSystemTypeName(ms, doc);
            systems.Add(new SystemInfo(ms.Id.Value, ms.Name ?? "Unnamed", typeName, Discipline.Duct));
            mechCount++;
        }

        var elecCount = 0;
        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            var typeName = es.SystemType.ToString();
            systems.Add(new SystemInfo(es.Id.Value, es.Name ?? "Unnamed", typeName, Discipline.Electrical));
            elecCount++;
        }

        systems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        DebugLog.Write("Service", $"EnumerateSystems: piping={pipingCount}, mech={mechCount}, elec={elecCount}, total={systems.Count}");
        return systems;
    }

    public static SystemGraph? ExtractSystemType(Document doc, string systemTypeName, Discipline discipline)
    {
        DebugLog.Write("Service", $"ExtractSystemType: type={systemTypeName}, discipline={discipline}");
        var matchingIds = FindSystemIdsByTypeName(doc, systemTypeName, discipline);
        DebugLog.Write("Service", $"ExtractSystemType: matchingIds={matchingIds.Count} [{string.Join(", ", matchingIds)}]");
        if (matchingIds.Count == 0) return null;

        var colorHex = GetLineColorHex(doc, matchingIds[0]);
        DebugLog.Write("Service", $"ExtractSystemType: colorHex={colorHex ?? "(null)"}");

        var graphs = new List<SystemGraph>();
        foreach (var systemId in matchingIds)
        {
            DebugLog.Write("Service", $"ExtractSystemType: extracting systemId={systemId}");
            var graph = ExtractSystem(doc, systemId);
            if (graph is null)
            {
                DebugLog.Write("Service", $"ExtractSystemType: systemId={systemId} returned null");
                continue;
            }

            DebugLog.Write("Service", $"ExtractSystemType: systemId={systemId} → {graph.Nodes.Count} nodes, {graph.Edges.Count} edges");
            var coloredEdges = graph.Edges
                .Select(e => e with { ColorHex = e.ColorHex ?? colorHex })
                .ToList();
            graphs.Add(graph with { SystemTypeName = systemTypeName, Edges = coloredEdges });
        }

        if (graphs.Count == 0)
        {
            DebugLog.Write("Service", "ExtractSystemType: no graphs extracted, returning null");
            return null;
        }

        var merged = GraphMerger.Merge(graphs);
        DebugLog.Write("Service", $"ExtractSystemType: merged → {merged.Nodes.Count} nodes, {merged.Edges.Count} edges, {merged.SystemIds.Count} systems");
        return merged;
    }

    public static SystemGraph? ExtractSingleSystem(Document doc, long systemId, string systemTypeName)
    {
        var graph = ExtractSystem(doc, systemId);
        if (graph is null) return null;

        var colorHex = GetLineColorHex(doc, systemId);
        var coloredEdges = graph.Edges
            .Select(e => e with { ColorHex = e.ColorHex ?? colorHex })
            .ToList();
        return graph with { SystemTypeName = systemTypeName, Edges = coloredEdges };
    }

    public static SystemGraph? ExtractSystem(Document doc, long systemId)
    {
        var element = doc.GetElement(new ElementId(systemId));
        if (element is not MEPSystem system)
        {
            DebugLog.Write("Service", $"ExtractSystem: systemId={systemId} is not MEPSystem (type={element?.GetType().Name ?? "null"})");
            return null;
        }

        DebugLog.Write("Service", $"ExtractSystem: systemId={systemId}, type={system.GetType().Name}, name={system.Name}");

        ISystemExtractor? extractor = system switch
        {
            PipingSystem => new PipingExtractor(),
            MechanicalSystem => new DuctExtractor(),
            ElectricalSystem => new ElectricalExtractor(),
            _ => null,
        };

        if (extractor is null)
        {
            DebugLog.Write("Service", $"ExtractSystem: no extractor for {system.GetType().Name}");
            return null;
        }

        var graph = extractor.Extract(system, doc);
        DebugLog.Write("Service", $"ExtractSystem: {extractor.GetType().Name} returned {(graph is null ? "null" : $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges")}");
        return graph;
    }

    public static List<SystemInfo> EnumerateElectricalPanels(Document doc, string electricalSystemTypeName)
    {
        var panels = new Dictionary<long, string>();
        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            if (es.SystemType.ToString() != electricalSystemTypeName) continue;
            var panel = es.BaseEquipment;
            if (panel is null) continue;
            panels.TryAdd(panel.Id.Value, panel.Name ?? "Unnamed Panel");
        }

        var result = panels
            .Select(kv => new SystemInfo(kv.Key, kv.Value, electricalSystemTypeName, Discipline.Electrical))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        DebugLog.Write("Service", $"EnumerateElectricalPanels: type={electricalSystemTypeName}, panels={result.Count}");
        return result;
    }

    public static SystemGraph? ExtractElectricalPanel(Document doc, long panelElementId)
    {
        ElectricalSystem? circuit = null;
        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            if (es.BaseEquipment?.Id.Value == panelElementId)
            {
                circuit = es;
                break;
            }
        }

        if (circuit is null)
        {
            DebugLog.Write("Service", $"ExtractElectricalPanel: no circuit found for panel {panelElementId}");
            return null;
        }

        var extractor = new ElectricalExtractor();
        var graph = extractor.Extract(circuit, doc);
        DebugLog.Write("Service", $"ExtractElectricalPanel: panel={panelElementId} → {graph.Nodes.Count} nodes, {graph.Edges.Count} edges");
        return graph;
    }

    public static SystemGraph? ExtractAllElectricalPanels(Document doc, string systemTypeName)
    {
        var childIds = new HashSet<long>();
        var panelIds = new HashSet<long>();
        var panellessCircuits = new List<ElectricalSystem>();

        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            if (es.SystemType.ToString() != systemTypeName) continue;

            FamilyInstance? panel;
            try { panel = es.BaseEquipment; }
            catch { panel = null; }

            if (panel is not null)
            {
                panelIds.Add(panel.Id.Value);
                foreach (Element child in es.Elements)
                {
                    if (child is not null)
                        childIds.Add(child.Id.Value);
                }
            }
            else
            {
                panellessCircuits.Add(es);
            }
        }

        var graphs = new List<SystemGraph>();

        var topLevel = panelIds.Where(id => !childIds.Contains(id)).ToList();
        foreach (var panelId in topLevel)
        {
            var graph = ExtractElectricalPanel(doc, panelId);
            if (graph is not null)
                graphs.Add(graph);
        }

        var extractor = new ElectricalExtractor();
        foreach (var circuit in panellessCircuits)
        {
            var graph = extractor.Extract(circuit, doc);
            if (graph is not null && graph.Nodes.Count > 0)
                graphs.Add(graph);
        }

        DebugLog.Write("Service", $"ExtractAllElectricalPanels: type={systemTypeName}, panels={panelIds.Count}, topLevel={topLevel.Count}, panelless={panellessCircuits.Count}, graphs={graphs.Count}");

        return graphs.Count switch
        {
            0 => null,
            1 => graphs[0],
            _ => GraphMerger.Merge(graphs),
        };
    }

    public static CriticalPathInfo? ExtractCriticalPath(Document doc, IReadOnlyList<long> systemIds)
    {
        var allElementIds = new HashSet<long>();
        var pressureDrops = new Dictionary<long, double>();
        var elementSections = new Dictionary<long, HashSet<int>>();
        double totalPressureLoss = 0;

        foreach (var systemId in systemIds)
        {
            var element = doc.GetElement(new ElementId(systemId));
            if (element is not MEPSystem ms) continue;

            IList<int> sectionNums;
            try
            {
                sectionNums = ms.GetCriticalPathSectionNumbers();
            }
            catch
            {
                continue;
            }
            if (sectionNums is null || sectionNums.Count == 0) continue;

            try { totalPressureLoss = Math.Max(totalPressureLoss, ms.PressureLossOfCriticalPath); }
            catch { }

            foreach (var num in sectionNums)
            {
                MEPSection? section;
                try { section = ms.GetSectionByNumber(num); }
                catch { continue; }
                if (section is null) continue;

                foreach (var eid in section.GetElementIds())
                {
                    allElementIds.Add(eid.Value);

                    if (!elementSections.TryGetValue(eid.Value, out var sections))
                    {
                        sections = [];
                        elementSections[eid.Value] = sections;
                    }
                    sections.Add(num);

                    try
                    {
                        var drop = section.GetPressureDrop(eid);
                        pressureDrops.TryAdd(eid.Value, drop);
                    }
                    catch { }
                }
            }
        }

        if (allElementIds.Count == 0) return null;

        DebugLog.Write("Service", $"ExtractCriticalPath: {allElementIds.Count} elements, {elementSections.Count} section-mapped, totalLoss={totalPressureLoss:F4}");
        return new CriticalPathInfo
        {
            ElementIds = allElementIds,
            TotalPressureLoss = totalPressureLoss,
            ElementPressureDrops = pressureDrops,
            ElementSections = elementSections.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlySet<int>)kv.Value),
        };
    }

    private static string GetMepSystemTypeName(MEPSystem system, Document doc)
    {
        var typeId = system.GetTypeId();
        if (typeId != ElementId.InvalidElementId)
        {
            var typeElement = doc.GetElement(typeId);
            if (typeElement?.Name is { } name && name.Length > 0)
                return name;
        }
        return system.Name ?? "Unnamed";
    }

    private static string? GetLineColorHex(Document doc, long systemId)
    {
        var element = doc.GetElement(new ElementId(systemId));
        if (element is not MEPSystem system) return null;

        var typeId = system.GetTypeId();
        if (typeId == ElementId.InvalidElementId) return null;

        if (doc.GetElement(typeId) is not MEPSystemType systemType) return null;
        var color = systemType.LineColor;
        if (!color.IsValid) return null;

        return $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
    }

    private static List<long> FindSystemIdsByTypeName(Document doc, string systemTypeName, Discipline discipline)
    {
        var ids = new List<long>();

        switch (discipline)
        {
            case Discipline.Piping:
                foreach (var ps in new FilteredElementCollector(doc)
                             .OfClass(typeof(PipingSystem))
                             .Cast<PipingSystem>())
                {
                    if (GetMepSystemTypeName(ps, doc) == systemTypeName)
                        ids.Add(ps.Id.Value);
                }
                break;

            case Discipline.Duct:
                foreach (var ms in new FilteredElementCollector(doc)
                             .OfClass(typeof(MechanicalSystem))
                             .Cast<MechanicalSystem>())
                {
                    if (GetMepSystemTypeName(ms, doc) == systemTypeName)
                        ids.Add(ms.Id.Value);
                }
                break;

            case Discipline.Electrical:
                foreach (var es in new FilteredElementCollector(doc)
                             .OfClass(typeof(ElectricalSystem))
                             .Cast<ElectricalSystem>())
                {
                    if (es.SystemType.ToString() == systemTypeName)
                        ids.Add(es.Id.Value);
                }
                break;
        }

        return ids;
    }
}
