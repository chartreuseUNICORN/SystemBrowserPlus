using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using SbPlus.Core.Serialization;
using SbPlus.Revit.Extraction;
using SbPlus.Revit.Sync;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SbPlus.Revit.App;

[Transaction(TransactionMode.Manual)]
public class ExtractSystemCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        var doc = uidoc.Document;

        MEPSystem? system = null;

        var selectedIds = uidoc.Selection.GetElementIds();
        if (selectedIds.Count > 0)
        {
            var selected = doc.GetElement(selectedIds.First());
            if (selected != null)
                system = FindMepSystem(selected);
        }

        if (system == null)
        {
            system = new FilteredElementCollector(doc)
                .OfClass(typeof(PipingSystem))
                .Cast<MEPSystem>()
                .FirstOrDefault();
        }

        if (system == null)
        {
            system = new FilteredElementCollector(doc)
                .OfClass(typeof(MechanicalSystem))
                .Cast<MEPSystem>()
                .FirstOrDefault();
        }

        if (system == null)
        {
            system = new FilteredElementCollector(doc)
                .OfClass(typeof(ElectricalSystem))
                .Cast<MEPSystem>()
                .FirstOrDefault();
        }

        if (system == null)
        {
            message = "No MEP system found in the document.";
            return Result.Failed;
        }

        var diag = BuildDiagnostics(system, doc);

        var graph = RevitSystemService.ExtractSystem(doc, system.Id.Value);
        if (graph == null)
        {
            message = $"Extraction returned null for {system.Name}.";
            return Result.Failed;
        }

        var json = SystemGraphSerializer.Serialize(graph);

        var combined = new StringBuilder();
        combined.AppendLine("=== DIAGNOSTICS ===");
        combined.AppendLine(diag);
        combined.AppendLine($"=== GRAPH SUMMARY ===");
        combined.AppendLine($"RootNodeId: {graph.RootNodeId ?? "(none)"}");
        combined.AppendLine($"Nodes: {graph.Nodes.Count}");
        combined.AppendLine($"  Panel: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Panel)}");
        combined.AppendLine($"  Equipment: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Equipment)}");
        combined.AppendLine($"  Terminal: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Terminal)}");
        combined.AppendLine($"  Apparatus: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Apparatus)}");
        var junctions = graph.Nodes.Where(n => n.Kind == SbPlus.Core.Model.NodeKind.Junction).ToList();
        var virtualJunctions = junctions.Count(n => n.Id.Contains("_j"));
        combined.AppendLine($"  Junction: {junctions.Count} ({virtualJunctions} virtual tap junctions)");
        combined.AppendLine($"  Segment: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Segment)}");
        combined.AppendLine($"  InlineComponent: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.InlineComponent)}");
        combined.AppendLine($"  Interface: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Interface)}");
        combined.AppendLine($"Edges: {graph.Edges.Count} (Modeled: {graph.Edges.Count(e => e.Kind == SbPlus.Core.Model.EdgeKind.Modeled)}, Logical: {graph.Edges.Count(e => e.Kind == SbPlus.Core.Model.EdgeKind.Logical)})");
        combined.AppendLine();
        combined.AppendLine("=== GRAPH JSON ===");
        combined.AppendLine(json);

        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SystemBrowserPlus", "logs");
        Directory.CreateDirectory(logsDir);
        var path = Path.Combine(logsDir, $"Extract_{system.Name ?? "system"}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(path, combined.ToString());
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

        return Result.Succeeded;
    }

    private static string BuildDiagnostics(MEPSystem system, Document doc)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"System: {system.Name} (Id: {system.Id.Value})");
        sb.AppendLine($"System Type: {system.GetType().Name}");
        sb.AppendLine($"Elements (terminals): {system.Elements.Size}");

        var baseEquip = system.BaseEquipment;
        sb.AppendLine($"BaseEquipment: {baseEquip?.Name ?? "(null)"} (Id: {baseEquip?.Id.Value})");

        if (system is PipingSystem ps)
            sb.AppendLine($"PipingNetwork (pipes/fittings): {ps.PipingNetwork.Size}");
        else if (system is MechanicalSystem ms)
            sb.AppendLine($"DuctNetwork (ducts/fittings): {ms.DuctNetwork.Size}");
        else if (system is ElectricalSystem es)
            sb.AppendLine($"ElectricalSystemType: {es.SystemType}, PanelName: {es.PanelName ?? "(none)"}, CircuitNumber: {es.CircuitNumber ?? "(none)"}");

        var categoryBreakdown = new Dictionary<string, List<string>>();
        var totalCount = 0;
        var seen = new HashSet<long>();

        foreach (Element element in system.Elements)
        {
            if (element is null) continue;
            seen.Add(element.Id.Value);
            totalCount++;
            AddElementToDiagnostics(element, categoryBreakdown, "T");
        }

        ElementSet? networkElements = null;
        if (system is PipingSystem ps2)
            networkElements = ps2.PipingNetwork;
        else if (system is MechanicalSystem ms2)
            networkElements = ms2.DuctNetwork;

        if (networkElements != null)
        {
            foreach (Element element in networkElements)
            {
                if (element is null || !seen.Add(element.Id.Value)) continue;
                totalCount++;
                AddElementToDiagnostics(element, categoryBreakdown, "N");
            }
        }

        sb.AppendLine($"Total elements in system: {totalCount}");
        sb.AppendLine();

        foreach (var (cat, items) in categoryBreakdown.OrderByDescending(kv => kv.Value.Count))
        {
            sb.AppendLine($"{cat}: {items.Count}");
            foreach (var item in items)
                sb.AppendLine(item);
        }

        return sb.ToString();
    }

    private static void AddElementToDiagnostics(Element element, Dictionary<string, List<string>> categoryBreakdown, string source)
    {
        var catName = element.Category?.Name ?? "(no category)";
        var catId = element.Category?.BuiltInCategory.ToString() ?? "INVALID";
        var key = $"{catName} [{catId}]";

        if (!categoryBreakdown.ContainsKey(key))
            categoryBreakdown[key] = new List<string>();

        ConnectorSet? connectors = null;
        if (element is FamilyInstance fi)
            connectors = fi.MEPModel?.ConnectorManager?.Connectors;
        else if (element is MEPCurve curve)
            connectors = curve.ConnectorManager?.Connectors;

        var connDetails = new StringBuilder();
        if (connectors != null)
        {
            var physConnectors = new List<string>();
            foreach (Connector c in connectors)
            {
                if (c.ConnectorType == ConnectorType.Logical) continue;
                var connectedTo = new List<string>();
                if (c.IsConnected)
                {
                    foreach (Connector rc in c.AllRefs)
                    {
                        if (rc.ConnectorType == ConnectorType.Logical) continue;
                        if (rc.Owner.Id.Value == element.Id.Value) continue;
                        var ownerCat = rc.Owner.Category?.BuiltInCategory.ToString() ?? "?";
                        connectedTo.Add($"{ownerCat}:{rc.Owner.Id.Value}");
                    }
                }
                var status = connectedTo.Count > 0 ? string.Join("+", connectedTo) : "open";
                var origin = c.ConnectorType != ConnectorType.Logical
                    ? $" @({c.Origin.X:F2},{c.Origin.Y:F2},{c.Origin.Z:F2})" : "";
                physConnectors.Add($"c{c.Id}({c.ConnectorType},{c.Domain}){origin}->{status}");
            }
            connDetails.Append($" [{physConnectors.Count} phys: {string.Join(", ", physConnectors)}]");
        }
        else
        {
            connDetails.Append(" [no connectors]");
        }

        var physConnCount = CountConnected(connectors);
        var kind = NodeClassifier.Classify(element, physConnCount);

        categoryBreakdown[key].Add(
            $"  [{source}] Id:{element.Id.Value} \"{element.Name}\" kind={kind}{connDetails}");
    }

    private static int CountConnected(ConnectorSet? connectors)
    {
        if (connectors == null) return 0;
        var count = 0;
        foreach (Connector c in connectors)
        {
            if (c.ConnectorType != ConnectorType.Logical && c.IsConnected)
                count++;
        }
        return count;
    }

    private static MEPSystem? FindMepSystem(Element element)
    {
        if (element is MEPSystem sys)
            return sys;

        if (element is FamilyInstance fi2)
        {
            var elecSystems = fi2.MEPModel?.GetElectricalSystems();
            if (elecSystems is not null)
            {
                foreach (ElectricalSystem es in elecSystems)
                    return es;
            }
        }

        ConnectorSet? connectors = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };

        if (connectors == null) return null;

        foreach (Connector c in connectors)
        {
            if (c.MEPSystem is PipingSystem or MechanicalSystem or ElectricalSystem)
                return c.MEPSystem;
        }

        return null;
    }
}
