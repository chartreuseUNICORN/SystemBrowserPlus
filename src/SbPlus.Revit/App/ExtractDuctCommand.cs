using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using SbPlus.Core.Serialization;
using SbPlus.Revit.Extraction;
using SbPlus.Revit.Sync;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SbPlus.Revit.App;

[Transaction(TransactionMode.Manual)]
public class ExtractDuctCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        var doc = uidoc.Document;

        var system = new FilteredElementCollector(doc)
            .OfClass(typeof(MechanicalSystem))
            .Cast<MechanicalSystem>()
            .FirstOrDefault();

        if (system == null)
        {
            message = "No mechanical/duct system found in the document.";
            return Result.Failed;
        }

        var diag = BuildDiagnostics(system);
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
        combined.AppendLine($"  Equipment: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Equipment)}");
        combined.AppendLine($"  Terminal: {graph.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Terminal)}");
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

    private static string BuildDiagnostics(MechanicalSystem system)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"System: {system.Name} (Id: {system.Id.Value})");
        sb.AppendLine($"System Type: MechanicalSystem");
        var baseEquip = system.BaseEquipment;
        sb.AppendLine($"BaseEquipment: {baseEquip?.Name ?? "(null)"} (Id: {baseEquip?.Id.Value})");
        sb.AppendLine($"Elements (terminals): {system.Elements.Size}");
        sb.AppendLine($"DuctNetwork (ducts/fittings): {system.DuctNetwork.Size}");

        var categoryBreakdown = new Dictionary<string, List<string>>();
        var totalCount = 0;
        var seen = new HashSet<long>();

        foreach (Element element in system.Elements)
        {
            if (element is null) continue;
            seen.Add(element.Id.Value);
            totalCount++;
            AddElement(element, categoryBreakdown, "T", system.Id.Value);
        }

        foreach (Element element in system.DuctNetwork)
        {
            if (element is null || !seen.Add(element.Id.Value)) continue;
            totalCount++;
            AddElement(element, categoryBreakdown, "N", system.Id.Value);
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

    private static void AddElement(Element element, Dictionary<string, List<string>> breakdown, string source, long systemId)
    {
        var catName = element.Category?.Name ?? "(no category)";
        var catId = element.Category?.BuiltInCategory.ToString() ?? "INVALID";
        var key = $"{catName} [{catId}]";

        if (!breakdown.ContainsKey(key))
            breakdown[key] = [];

        ConnectorSet? connectors = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };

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

        var physConnCount = CountPhysicalConnected(connectors);
        var kind = NodeClassifier.Classify(element, physConnCount);

        breakdown[key].Add(
            $"  [{source}] Id:{element.Id.Value} \"{element.Name}\" kind={kind}{connDetails}");
    }

    private static int CountPhysicalConnected(ConnectorSet? connectors)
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
}
