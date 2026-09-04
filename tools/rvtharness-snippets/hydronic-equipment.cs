// rvtharness query snippet — equipment connector signatures for hydronic / other piping systems.
//   rvtharness query --file tools\rvtharness-snippets\hydronic-equipment.cs --using Autodesk.Revit.DB.Plumbing
// Only MEPSystem.Elements (terminal equipment) — inline pumps live in PipingNetwork, see loop-closing.cs.
var outList = new List<object>();
foreach (var ps in new FilteredElementCollector(doc).OfClass(typeof(PipingSystem)).Cast<PipingSystem>())
{
    var st = ps.SystemType;
    if (st != PipeSystemType.SupplyHydronic && st != PipeSystemType.ReturnHydronic && st != PipeSystemType.OtherPipe) continue;
    foreach (Element e in ps.Elements)
    {
        if (e is not FamilyInstance fi) continue;
        var cat = e.Category?.BuiltInCategory;
        if (cat != BuiltInCategory.OST_MechanicalEquipment && cat != BuiltInCategory.OST_PlumbingFixtures) continue;
        var d = new Dictionary<string, object>();
        d["system"] = ps.Name; d["sysType"] = st.ToString(); d["id"] = e.Id.Value; d["name"] = e.Name;
        d["family"] = fi.Symbol?.FamilyName; d["cat"] = e.Category?.Name;
        d["isBase"] = ps.BaseEquipment?.Id.Value == e.Id.Value;
        var conns = new List<string>();
        var cs = fi.MEPModel?.ConnectorManager?.Connectors;
        if (cs != null)
            foreach (Connector c in cs)
            {
                if (c.Domain != Domain.DomainPiping) continue;
                string dir; try { dir = c.Direction.ToString(); } catch { dir = "ERR"; }
                string pst; try { pst = c.PipeSystemType.ToString(); } catch { pst = "ERR"; }
                conns.Add($"c{c.Id}:{c.ConnectorType}:{dir}:{pst}:sys={c.MEPSystem?.Name ?? "-"}:conn={c.IsConnected}");
            }
        d["connectors"] = conns;
        outList.Add(d);
    }
}
return outList;
