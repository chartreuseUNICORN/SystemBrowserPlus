using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using SbPlus.Core.Serialization;
using SbPlus.Revit.Extraction;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SbPlus.Revit.App;

[Transaction(TransactionMode.Manual)]
public class ExtractSystemCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        var doc = uidoc.Document;

        PipingSystem? system = null;

        var selectedIds = uidoc.Selection.GetElementIds();
        if (selectedIds.Count > 0)
        {
            var selected = doc.GetElement(selectedIds.First());
            if (selected != null)
            {
                system = FindPipingSystem(selected, doc);
            }
        }

        if (system == null)
        {
            system = new FilteredElementCollector(doc)
                .OfClass(typeof(PipingSystem))
                .Cast<PipingSystem>()
                .FirstOrDefault();
        }

        if (system == null)
        {
            message = "No piping system found in the document.";
            return Result.Failed;
        }

        // Diagnostic: dump system element breakdown before extraction.
        var diag = BuildDiagnostics(system, doc);

        var extractor = new PipingExtractor();
        var graph = extractor.Extract(system, doc);
        var json = SystemGraphSerializer.Serialize(graph);

        // Combine diagnostics + graph JSON.
        var combined = new StringBuilder();
        combined.AppendLine("=== DIAGNOSTICS ===");
        combined.AppendLine(diag);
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

    private static string BuildDiagnostics(PipingSystem system, Document doc)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"System: {system.Name} (Id: {system.Id.Value})");
        sb.AppendLine($"System Type: {system.GetType().Name}");
        sb.AppendLine($"BaseEquipment: {system.BaseEquipment?.Name ?? "(null)"} (Id: {system.BaseEquipment?.Id.Value})");

        var categoryBreakdown = new Dictionary<string, List<string>>();
        var totalCount = 0;

        foreach (Element element in system.Elements)
        {
            if (element is null) continue;
            totalCount++;

            var catName = element.Category?.Name ?? "(no category)";
            var catId = element.Category?.BuiltInCategory.ToString() ?? "INVALID";
            var key = $"{catName} [{catId}]";

            if (!categoryBreakdown.ContainsKey(key))
                categoryBreakdown[key] = new List<string>();

            // Track connector info for first few of each category.
            var connInfo = "";
            ConnectorSet? connectors = null;
            if (element is FamilyInstance fi)
                connectors = fi.MEPModel?.ConnectorManager?.Connectors;
            else if (element is MEPCurve curve)
                connectors = curve.ConnectorManager?.Connectors;

            if (connectors != null)
            {
                var total = 0;
                var connected = 0;
                foreach (Connector c in connectors)
                {
                    total++;
                    if (c.IsConnected) connected++;
                }
                connInfo = $" [connectors: {connected}/{total} connected]";
            }
            else
            {
                connInfo = " [no connectors found]";
            }

            var sig = NodeClassifier.IsSignificantNode(element, CountConnected(connectors));
            var isRun = NodeClassifier.IsRunSegment(element);
            var isInline = NodeClassifier.IsInlineComponent(element);
            var skip = NodeClassifier.ShouldSkip(element);

            categoryBreakdown[key].Add(
                $"  Id:{element.Id.Value} Name:\"{element.Name}\"{connInfo} sig={sig} run={isRun} inline={isInline} skip={skip}");
        }

        sb.AppendLine($"Total elements in system: {totalCount}");
        sb.AppendLine();

        foreach (var (cat, items) in categoryBreakdown.OrderByDescending(kv => kv.Value.Count))
        {
            sb.AppendLine($"{cat}: {items.Count}");
            foreach (var item in items.Take(10))
                sb.AppendLine(item);
            if (items.Count > 10)
                sb.AppendLine($"  ... and {items.Count - 10} more");
        }

        return sb.ToString();
    }

    private static int CountConnected(ConnectorSet? connectors)
    {
        if (connectors == null) return 0;
        var count = 0;
        foreach (Connector c in connectors)
        {
            if (c.IsConnected) count++;
        }
        return count;
    }

    private static PipingSystem? FindPipingSystem(Element element, Document doc)
    {
        // Check if element IS a piping system.
        if (element is PipingSystem ps)
        {
            return ps;
        }

        // Check if element belongs to a piping system via MEPModel.
        if (element is FamilyInstance fi)
        {
            var connectors = fi.MEPModel?.ConnectorManager?.Connectors;
            if (connectors != null)
            {
                foreach (Connector c in connectors)
                {
                    if (c.MEPSystem is PipingSystem pipingSystem)
                    {
                        return pipingSystem;
                    }
                }
            }
        }

        // Check MEPCurve (pipe).
        if (element is MEPCurve curve)
        {
            var connectors = curve.ConnectorManager?.Connectors;
            if (connectors != null)
            {
                foreach (Connector c in connectors)
                {
                    if (c.MEPSystem is PipingSystem pipingSystem)
                    {
                        return pipingSystem;
                    }
                }
            }
        }

        return null;
    }
}
