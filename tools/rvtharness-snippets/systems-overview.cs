// rvtharness query snippet — per-PipingSystem overview with loop metrics.
// Run from the repo root (hotreload.json is found by walking up):
//   rvtharness query --file tools\rvtharness-snippets\systems-overview.cs --using Autodesk.Revit.DB.Plumbing
// Read-only: the shim runs it in a rolled-back sandbox transaction.
var outList = new List<object>();
foreach (var ps in new FilteredElementCollector(doc).OfClass(typeof(PipingSystem)).Cast<PipingSystem>())
{
    var d = new Dictionary<string, object>();
    d["id"] = ps.Id.Value; d["name"] = ps.Name; d["sysType"] = ps.SystemType.ToString();
    var mt = doc.GetElement(ps.GetTypeId()) as MEPSystemType;
    d["typeName"] = mt?.Name; d["classification"] = mt?.SystemClassification.ToString();
    var be = ps.BaseEquipment;
    d["baseEquip"] = be == null ? null : $"{be.Id.Value}:{be.Name}:{be.Category?.Name}";
    d["elements"] = ps.Elements.Size; d["network"] = ps.PipingNetwork.Size;
    d["wellConnected"] = ps.IsWellConnected; d["multiNet"] = ps.IsMultipleNetwork;
    try
    {
        object p = ps.GetPumpSets(); d["pumpSetsType"] = p.GetType().Name;
        var l = new List<string>();
        if (p is System.Collections.IEnumerable en)
            foreach (var i in en)
            {
                if (i is System.Collections.IEnumerable en2 && !(i is string))
                    l.Add("[" + string.Join(",", en2.Cast<object>().Select(o => o.ToString())) + "]");
                else l.Add(i.ToString());
            }
        d["pumpSets"] = l;
    }
    catch (Exception ex) { d["pumpSets"] = "ERR " + ex.GetType().Name + ": " + ex.Message; }

    // Undirected connector graph over Elements ∪ PipingNetwork → cyclomatic number = E - N + C (loops if > 0)
    var ids = new HashSet<long>();
    foreach (Element e in ps.Elements) if (e != null) ids.Add(e.Id.Value);
    foreach (Element e in ps.PipingNetwork) if (e != null) ids.Add(e.Id.Value);
    var edges = new HashSet<(long, long)>(); int taps = 0; int open = 0; var cats = new Dictionary<string, int>();
    foreach (var id in ids)
    {
        var e = doc.GetElement(new ElementId(id));
        var cn = e.Category?.Name ?? "?"; cats[cn] = cats.GetValueOrDefault(cn) + 1;
        ConnectorSet cs = e is FamilyInstance fi ? fi.MEPModel?.ConnectorManager?.Connectors : (e as MEPCurve)?.ConnectorManager?.Connectors;
        if (cs == null) continue; int phys = 0;
        foreach (Connector c in cs)
        {
            if (c.Domain != Domain.DomainPiping || c.ConnectorType == ConnectorType.Logical) continue;
            if (!c.IsConnected) { open++; continue; }
            phys++;
            foreach (Connector r in c.AllRefs)
            {
                if (r.ConnectorType == ConnectorType.Logical || r.Domain != Domain.DomainPiping) continue;
                var o = r.Owner.Id.Value; if (o == id || !ids.Contains(o)) continue;
                edges.Add((Math.Min(id, o), Math.Max(id, o)));
            }
        }
        if (e is MEPCurve && phys >= 3) taps++;
    }
    var adj = new Dictionary<long, List<long>>(); foreach (var id in ids) adj[id] = new List<long>();
    foreach (var (a, b) in edges) { adj[a].Add(b); adj[b].Add(a); }
    var seen = new HashSet<long>(); int comps = 0;
    foreach (var id in ids)
    {
        if (!seen.Add(id)) continue; comps++;
        var stk = new Stack<long>(); stk.Push(id);
        while (stk.Count > 0) { var x = stk.Pop(); foreach (var y in adj[x]) if (seen.Add(y)) stk.Push(y); }
    }
    d["nodes"] = ids.Count; d["edges"] = edges.Count; d["components"] = comps;
    d["cyclomatic"] = edges.Count - ids.Count + comps; d["tappedPipes"] = taps; d["openConnectors"] = open; d["cats"] = cats;
    outList.Add(d);
}
return outList;
