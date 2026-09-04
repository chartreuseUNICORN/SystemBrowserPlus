// rvtharness query snippet — for given PipingSystem ids: all equipment/accessories (terminal [T] vs
// network-only [N]) with connector signatures, BFS loop-closing edges, and branch points (≥3 connectors).
//   rvtharness query --file tools\rvtharness-snippets\loop-closing.cs --using Autodesk.Revit.DB.Plumbing
// Edit `targets` for the model at hand (these are the four large systems of _MEP_TechDemo_R25).
var targets = new long[] { 1061999, 1101803, 1101805, 1101804 };
var outList = new List<object>();
foreach (var sid in targets)
{
    var ps = doc.GetElement(new ElementId(sid)) as PipingSystem; if (ps == null) continue;
    var d = new Dictionary<string, object>(); d["system"] = ps.Name; d["sysType"] = ps.SystemType.ToString();
    var termIds = new HashSet<long>(); foreach (Element e in ps.Elements) if (e != null) termIds.Add(e.Id.Value);
    var ids = new HashSet<long>(termIds); foreach (Element e in ps.PipingNetwork) if (e != null) ids.Add(e.Id.Value);
    var equip = new List<string>();
    var adj = new Dictionary<long, List<long>>(); foreach (var id in ids) adj[id] = new List<long>();
    var edges = new HashSet<(long, long)>();
    foreach (var id in ids)
    {
        var e = doc.GetElement(new ElementId(id));
        ConnectorSet cs = e is FamilyInstance fi ? fi.MEPModel?.ConnectorManager?.Connectors : (e as MEPCurve)?.ConnectorManager?.Connectors;
        var cat = e.Category?.BuiltInCategory;
        if (cat == BuiltInCategory.OST_MechanicalEquipment || cat == BuiltInCategory.OST_PipeAccessory || cat == BuiltInCategory.OST_PlumbingFixtures)
        {
            var conns = new List<string>();
            if (cs != null)
                foreach (Connector c in cs)
                {
                    if (c.Domain != Domain.DomainPiping || c.ConnectorType == ConnectorType.Logical) continue;
                    string dir; try { dir = c.Direction.ToString(); } catch { dir = "ERR"; }
                    conns.Add($"{dir}/{c.PipeSystemType}/sys={c.MEPSystem?.Name ?? "-"}/{(c.IsConnected ? "conn" : "open")}");
                }
            var fam = (e as FamilyInstance)?.Symbol?.FamilyName;
            equip.Add($"{id} {(termIds.Contains(id) ? "[T]" : "[N]")} {e.Category?.Name} fam={fam} name={e.Name} :: {string.Join(" | ", conns)}");
        }
        if (cs == null) continue;
        foreach (Connector c in cs)
        {
            if (c.Domain != Domain.DomainPiping || c.ConnectorType == ConnectorType.Logical || !c.IsConnected) continue;
            foreach (Connector r in c.AllRefs)
            {
                if (r.ConnectorType == ConnectorType.Logical || r.Domain != Domain.DomainPiping) continue;
                var o = r.Owner.Id.Value; if (o == id || !ids.Contains(o)) continue;
                if (edges.Add((Math.Min(id, o), Math.Max(id, o)))) { adj[id].Add(o); adj[o].Add(id); }
            }
        }
    }
    d["equipment"] = equip;
    var seen = new HashSet<long>(); var parent = new Dictionary<long, long>(); var closing = new List<string>();
    var start = ids.First(); seen.Add(start); parent[start] = -1; var q = new Queue<long>(); q.Enqueue(start);
    while (q.Count > 0)
    {
        var x = q.Dequeue();
        foreach (var y in adj[x])
        {
            if (y == parent[x]) continue;
            if (seen.Add(y)) { parent[y] = x; q.Enqueue(y); }
            else if (x < y)
            {
                var ex = doc.GetElement(new ElementId(x)); var ey = doc.GetElement(new ElementId(y));
                closing.Add($"{x}({ex.Category?.Name}:{ex.Name}) <-> {y}({ey.Category?.Name}:{ey.Name})");
            }
        }
    }
    d["closingEdges"] = closing;
    var multi = new List<string>();
    foreach (var id in ids)
    {
        var e = doc.GetElement(new ElementId(id));
        if (e is MEPCurve mc)
        {
            int n = 0; foreach (Connector c in mc.ConnectorManager.Connectors) if (c.ConnectorType != ConnectorType.Logical && c.IsConnected) n++;
            if (n >= 3) multi.Add($"pipe {id} conn={n}");
        }
        else if (e is FamilyInstance f && e.Category?.BuiltInCategory == BuiltInCategory.OST_PipeFitting)
        {
            int n = 0; foreach (Connector c in f.MEPModel.ConnectorManager.Connectors) if (c.ConnectorType != ConnectorType.Logical && c.IsConnected) n++;
            if (n >= 3) multi.Add($"fitting {id} {f.Symbol?.FamilyName} conn={n}");
        }
    }
    d["branchPoints"] = multi;
    outList.Add(d);
}
return outList;
