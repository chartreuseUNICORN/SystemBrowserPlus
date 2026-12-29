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
        var doc = uidoc?.Document;
        if (doc == null)
        {
            message = "No active document.";
            return Result.Failed;
        }

        var systems = ResolveSystems(uidoc!, doc);
        if (systems.Count == 0)
        {
            message = "No MEP system found in the document.";
            return Result.Failed;
        }

        var roles = HydronicRoleClassifier.Classify(doc, systems);
        DebugLog.Write("ExtractSystemCommand",
            $"systems={systems.Count} [{string.Join(", ", systems.Select(s => s.Name))}], roles={roles.Count}");

        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SystemBrowserPlus", "logs");
        Directory.CreateDirectory(logsDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        var summary = new StringBuilder();
        summary.AppendLine($"Extract summary — {doc.Title} — {stamp}");
        summary.AppendLine($"Systems extracted: {systems.Count}");
        summary.AppendLine();

        string? lastPerSystemPath = null;
        var extracted = 0;
        var levels = new LevelResolver(doc);

        foreach (var system in systems)
        {
            var graph = RevitSystemService.ExtractSystem(doc, system.Id.Value, roles, levels);
            if (graph == null)
            {
                summary.AppendLine($"--- {system.Name} (Id:{system.Id.Value}): extraction returned null");
                summary.AppendLine();
                continue;
            }

            extracted++;
            lastPerSystemPath = WritePerSystemFile(logsDir, stamp, system, doc, graph);
            AppendSystemSummary(summary, system, graph, roles, doc);
        }

        if (extracted == 0)
        {
            message = "Extraction returned null for every system.";
            return Result.Failed;
        }

        AppendRoleTable(summary, roles, doc);

        var summaryPath = Path.Combine(logsDir, $"Extract_summary_{stamp}.txt");
        File.WriteAllText(summaryPath, summary.ToString());

        // One system (an explicit selection) keeps the old behaviour of opening its own
        // diagnostics file; a whole-model sweep opens only the summary.
        var toOpen = systems.Count == 1 && lastPerSystemPath != null ? lastPerSystemPath : summaryPath;
        Process.Start(new ProcessStartInfo(toOpen) { UseShellExecute = true });

        return Result.Succeeded;
    }

    /// <summary>
    /// A selected element resolves to its own system. With nothing selected, sweep every
    /// PipingSystem with a network big enough to be a real distribution loop — the tiny
    /// coil-stub systems (network &lt; 20) carry no useful topology.
    /// </summary>
    private const int MinPipingNetworkSize = 20;

    private static List<MEPSystem> ResolveSystems(UIDocument uidoc, Document doc)
    {
        var selectedIds = uidoc.Selection.GetElementIds();
        if (selectedIds.Count > 0)
        {
            var selected = doc.GetElement(selectedIds.First());
            var system = selected != null ? FindMepSystem(selected) : null;
            if (system != null)
                return [system];
        }

        var pipingSystems = new FilteredElementCollector(doc)
            .OfClass(typeof(PipingSystem))
            .Cast<PipingSystem>()
            .Where(ps => SafeNetworkSize(ps) >= MinPipingNetworkSize)
            .OrderBy(ps => ps.Id.Value)
            .Cast<MEPSystem>()
            .ToList();

        if (pipingSystems.Count > 0)
            return pipingSystems;

        var fallback = new FilteredElementCollector(doc)
            .OfClass(typeof(MechanicalSystem))
            .Cast<MEPSystem>()
            .FirstOrDefault()
            ?? new FilteredElementCollector(doc)
                .OfClass(typeof(ElectricalSystem))
                .Cast<MEPSystem>()
                .FirstOrDefault();

        return fallback != null ? [fallback] : [];
    }

    private static int SafeNetworkSize(PipingSystem ps)
    {
        try { return ps.PipingNetwork?.Size ?? 0; }
        catch { return 0; }
    }

    private static string WritePerSystemFile(
        string logsDir, string stamp, MEPSystem system, Document doc, SbPlus.Core.Model.SystemGraph graph)
    {
        var diag = BuildDiagnostics(system, doc);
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
        AppendCompactSummary(combined, graph);
        combined.AppendLine();
        GraphEndpointSummary.Append(combined, graph);
        combined.AppendLine();
        GraphLevelSummary.Append(combined, graph);
        combined.AppendLine();
        combined.AppendLine("=== GRAPH JSON ===");
        combined.AppendLine(json);

        var path = Path.Combine(logsDir, $"Extract_{Sanitize(system.Name ?? "system")}_{stamp}.txt");
        File.WriteAllText(path, combined.ToString());
        return path;
    }

    private static void AppendCompactSummary(StringBuilder sb, SbPlus.Core.Model.SystemGraph graph)
    {
        sb.AppendLine("=== COMPACT SUMMARY ===");
        try
        {
            var compact = SbPlus.Core.Layout.GraphCompactor.Compact(
                SbPlus.Core.Layout.ShownFittings.Mark(graph, new SbPlus.Core.Settings.DisciplineSettings()));

            sb.AppendLine($"Nodes: {compact.Nodes.Count} (was {graph.Nodes.Count})");
            sb.AppendLine(
                $"  Equipment: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Equipment)}" +
                $"  Terminal: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Terminal)}" +
                $"  Apparatus: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Apparatus)}" +
                $"  Junction: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Junction)}" +
                $"  Segment: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Segment)}" +
                $"  InlineComponent: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.InlineComponent)}" +
                $"  Panel: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Panel)}" +
                $"  Interface: {compact.Nodes.Count(n => n.Kind == SbPlus.Core.Model.NodeKind.Interface)}");

            foreach (var (label, g) in new[] { ("full", graph), ("compact", compact) })
            {
                var senses = g.Edges.Select(SbPlus.Core.Model.EdgeFlow.Get).ToList();
                sb.AppendLine(
                    $"Flow ({label}): forward {senses.Count(s => s == SbPlus.Core.Model.FlowSense.Forward)}" +
                    $", reversed {senses.Count(s => s == SbPlus.Core.Model.FlowSense.Reverse)}" +
                    $", unknown {senses.Count(s => s == SbPlus.Core.Model.FlowSense.Unknown)}");
            }

            var compactEdges = compact.Edges.Count(e => e.Metadata.TryGetValue("Compact", out var v) && v is true);
            var parallelRunEdges = compact.Edges.Count(e => e.Metadata.ContainsKey("ParallelRuns"));
            var closingEdges = compact.Edges.Count(e => e.Metadata.TryGetValue("Closing", out var v) && v is true);
            sb.AppendLine(
                $"Edges: {compact.Edges.Count} (was {graph.Edges.Count}); compact edges: {compactEdges}; " +
                $"parallel-run edges: {parallelRunEdges}; closing: {closingEdges}");

            var runLengths = compact.Edges
                .Where(e => e.InlineComponents.Count > 0)
                .Select(e => e.InlineComponents.Count)
                .ToList();
            var folded = runLengths.Sum();
            var longest = runLengths.Count > 0 ? runLengths.Max() : 0;
            var histogram = string.Join(" ",
                runLengths.GroupBy(l => l).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"));
            sb.AppendLine($"Folded elements: {folded}; longest run: {longest}; runs by length: {(histogram.Length > 0 ? histogram : "(none)")}");
            sb.AppendLine($"Same instance: {ReferenceEquals(compact, graph)}");

            DebugLog.Write("ExtractSystemCommand",
                $"compact nodes {graph.Nodes.Count}->{compact.Nodes.Count}, edges {graph.Edges.Count}->{compact.Edges.Count}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"ERROR: {ex}");
        }
    }

    private static void AppendSystemSummary(
        StringBuilder sb,
        MEPSystem system,
        SbPlus.Core.Model.SystemGraph graph,
        IReadOnlyDictionary<long, SbPlus.Core.Model.NodeRole> roles,
        Document doc)
    {
        var systemType = system switch
        {
            PipingSystem ps => ps.SystemType.ToString(),
            MechanicalSystem ms => ms.SystemType.ToString(),
            ElectricalSystem es => es.SystemType.ToString(),
            _ => "(unknown)",
        };

        sb.AppendLine($"--- {system.Name} (Id:{system.Id.Value})");
        sb.AppendLine($"SystemType: {systemType}");
        sb.AppendLine($"Classifications: {(graph.Classifications.Count > 0 ? string.Join(", ", graph.Classifications) : "(none)")}");

        var rootNode = graph.Nodes.FirstOrDefault(n => n.Id == graph.RootNodeId);
        if (rootNode is null)
        {
            sb.AppendLine($"RootNodeId: {graph.RootNodeId ?? "(none)"}");
        }
        else
        {
            var rootRole = roles.TryGetValue(rootNode.ElementId, out var rr) ? rr.ToString() : "None";
            sb.AppendLine($"RootNodeId: {rootNode.Id} (elementId={rootNode.ElementId}, name=\"{rootNode.Name}\", role={rootRole})");
        }

        sb.AppendLine($"Nodes: {graph.Nodes.Count}");
        sb.AppendLine($"Edges: {graph.Edges.Count}");

        var byId = graph.Nodes.ToDictionary(n => n.Id);
        var closing = graph.Edges
            .Where(e => e.Metadata.TryGetValue("Closing", out var v) && v is true)
            .ToList();

        sb.AppendLine($"Closing edges: {closing.Count}");
        foreach (var edge in closing)
        {
            byId.TryGetValue(edge.SourceId, out var src);
            byId.TryGetValue(edge.TargetId, out var tgt);
            sb.AppendLine(
                $"  {src?.ElementId.ToString() ?? edge.SourceId} <-> {tgt?.ElementId.ToString() ?? edge.TargetId} " +
                $"({src?.Category ?? "?"} / {tgt?.Category ?? "?"})");
        }

        sb.AppendLine();
    }

    private static void AppendRoleTable(
        StringBuilder sb,
        IReadOnlyDictionary<long, SbPlus.Core.Model.NodeRole> roles,
        Document doc)
    {
        sb.AppendLine($"=== ROLES ({roles.Count}) ===");
        foreach (var (elementId, role) in roles.OrderBy(kv => kv.Key))
        {
            var family = "(unknown)";
            try
            {
                if (doc.GetElement(new ElementId(elementId)) is FamilyInstance fi)
                    family = fi.Symbol?.FamilyName ?? "(none)";
            }
            catch { }

            sb.AppendLine($"  {elementId}\t{family}\t{role}");
        }
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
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
