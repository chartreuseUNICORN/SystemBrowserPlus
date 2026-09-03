using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SbPlus.Revit.App;

/// <summary>
/// Diagnostic: dumps instance + type parameter names for Air Terminal elements so
/// label format placeholders ({Airflow}, {Type Mark}, …) can be checked against the
/// names LookupParameter actually resolves.
/// </summary>
[Transaction(TransactionMode.ReadOnly)]
public class ProbeParamsCommand : IExternalCommand
{
    private static readonly string[] ProbeNames = ["Airflow", "Type Mark", "Flow", "Air Flow"];

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument?.Document;
        if (doc is null)
        {
            message = "No active document.";
            return Result.Failed;
        }

        var terminals = new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.OST_DuctTerminal)
            .WhereElementIsNotElementType()
            .Take(3)
            .ToList();

        if (terminals.Count == 0)
        {
            message = "No Air Terminal instances found in the document.";
            return Result.Failed;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Document: {doc.Title}");
        sb.AppendLine($"Air Terminal instances probed: {terminals.Count}");
        sb.AppendLine();

        var first = true;
        foreach (var elem in terminals)
        {
            var typeElem = doc.GetElement(elem.GetTypeId());
            sb.AppendLine($"=== {elem.Name} (Id:{elem.Id.Value}, Type: {typeElem?.Name ?? "(none)"}) ===");

            sb.AppendLine("--- LookupParameter probes ---");
            foreach (var name in ProbeNames)
            {
                sb.AppendLine($"  \"{name}\": instance={Describe(elem.LookupParameter(name))}, type={Describe(typeElem?.LookupParameter(name))}");
            }

            sb.AppendLine(first
                ? "--- Instance parameters (all) ---"
                : "--- Instance parameters (flow/mark only) ---");
            DumpParams(sb, elem, includeAll: first);
            sb.AppendLine(first
                ? "--- Type parameters (all) ---"
                : "--- Type parameters (flow/mark only) ---");
            if (typeElem is not null) DumpParams(sb, typeElem, includeAll: first);
            sb.AppendLine();
            first = false;
        }

        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SystemBrowserPlus", "logs");
        Directory.CreateDirectory(logsDir);
        var path = Path.Combine(logsDir, $"ProbeParams_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(path, sb.ToString());
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

        return Result.Succeeded;
    }

    private static void DumpParams(StringBuilder sb, Element elem, bool includeAll)
    {
        var rows = new List<string>();
        foreach (Parameter p in elem.Parameters)
        {
            var name = p.Definition?.Name ?? "(unnamed)";
            if (!includeAll
                && !name.Contains("flow", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("mark", StringComparison.OrdinalIgnoreCase))
                continue;
            rows.Add($"  \"{name}\" [{p.StorageType}] shared={p.IsShared} AsString={Quote(p.AsString())} AsValueString={Quote(p.AsValueString())}");
        }
        rows.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows) sb.AppendLine(row);
        if (rows.Count == 0) sb.AppendLine("  (none matched)");
    }

    private static string Describe(Parameter? p) =>
        p is null
            ? "NOT FOUND"
            : $"[{p.StorageType}] AsString={Quote(p.AsString())} AsValueString={Quote(p.AsValueString())}";

    private static string Quote(string? s) => s is null ? "(null)" : $"\"{s}\"";
}
