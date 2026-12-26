// rvtharness query snippet — what a Connector will actually tell us, per domain and connector type.
// Run from the repo root (hotreload.json is found by walking up):
//   rvtharness query --file tools\rvtharness-snippets\connector-endpoint-probe.cs --using Autodesk.Revit.DB.Plumbing --using Autodesk.Revit.DB.Electrical
// Read-only: the shim runs it in a rolled-back sandbox transaction.
//
// Answers the LIVE-CHECK questions behind ConnectorEndpointReader:
//   - does Direction throw on DomainElectrical / on ConnectorType.Logical?
//   - is CoordinateSystem readable on electrical End connectors?
//   - does FamilyInstance.GetTransform().HasReflection track the Mirrored parameter?
//   - what connector types are MEPSystem.BaseEquipmentConnector and a circuit device connector?
//
// Sources: the current selection if non-empty, otherwise a few mechanical-equipment instances
// on hydronic systems (chillers/pumps) plus the first electrical circuit with a panel.
var outList = new List<object>();

Func<Element, object> probeElement = (Element e) =>
{
    var d = new Dictionary<string, object>();
    d["id"] = e.Id.Value; d["name"] = e.Name; d["cat"] = e.Category?.Name;
    d["type"] = e.GetType().Name;

    var fi = e as FamilyInstance;
    if (fi != null)
    {
        try
        {
            var t = fi.GetTransform();
            d["hasReflection"] = t.HasReflection;
            d["transformOrigin"] = $"({t.Origin.X:F3},{t.Origin.Y:F3},{t.Origin.Z:F3})";
        }
        catch (Exception ex) { d["hasReflection"] = "ERR " + ex.GetType().Name; }
        try
        {
            var p = fi.get_Parameter(BuiltInParameter.INSTANCE_MIRRORED_PARAM);
            d["mirroredParam"] = p == null ? "(no param)" : p.AsInteger().ToString();
        }
        catch (Exception ex) { d["mirroredParam"] = "ERR " + ex.GetType().Name; }
        d["family"] = fi.Symbol?.FamilyName;
    }

    ConnectorSet cs = fi != null
        ? fi.MEPModel?.ConnectorManager?.Connectors
        : (e as MEPCurve)?.ConnectorManager?.Connectors;

    var conns = new List<string>();
    if (cs != null)
        foreach (Connector c in cs)
        {
            var parts = new List<string>();
            int cid = -1;
            try { cid = c.Id; parts.Add("c" + cid); } catch (Exception ex) { parts.Add("id=ERR " + ex.GetType().Name); }
            try { parts.Add(c.ConnectorType.ToString()); } catch { parts.Add("type=ERR"); }
            try { parts.Add(c.Domain.ToString()); } catch { parts.Add("domain=ERR"); }
            try { parts.Add("dir=" + c.Direction.ToString()); } catch (Exception ex) { parts.Add("dir=ERR " + ex.GetType().Name); }
            try { parts.Add("connected=" + c.IsConnected); } catch { parts.Add("connected=ERR"); }
            try { parts.Add("sys=" + (c.MEPSystem == null ? "-" : c.MEPSystem.Id.Value + ":" + c.MEPSystem.GetType().Name)); }
            catch (Exception ex) { parts.Add("sys=ERR " + ex.GetType().Name); }
            try
            {
                var t = c.CoordinateSystem;
                parts.Add($"csBasisZ=({t.BasisZ.X:F3},{t.BasisZ.Y:F3},{t.BasisZ.Z:F3})");
            }
            catch (Exception ex) { parts.Add("cs=ERR " + ex.GetType().Name); }
            try { parts.Add($"origin=({c.Origin.X:F3},{c.Origin.Y:F3},{c.Origin.Z:F3})"); }
            catch (Exception ex) { parts.Add("origin=ERR " + ex.GetType().Name); }
            if (fi != null)
            {
                try
                {
                    var inv = fi.GetTransform().Inverse;
                    var ln = inv.OfVector(c.CoordinateSystem.BasisZ);
                    var lo = inv.OfPoint(c.Origin);
                    parts.Add($"localNormal=({ln.X:F3},{ln.Y:F3},{ln.Z:F3})");
                    parts.Add($"localOrigin=({lo.X:F3},{lo.Y:F3},{lo.Z:F3})");
                }
                catch (Exception ex) { parts.Add("local=ERR " + ex.GetType().Name); }
            }
            conns.Add(string.Join(" ", parts));
        }
    else conns.Add("(no connector manager)");

    d["connectors"] = conns;
    return d;
};

// uidoc may be null when the harness runs without an active UI document.
ICollection<ElementId> selected = uidoc == null ? new List<ElementId>() : uidoc.Selection.GetElementIds();
if (selected.Count > 0)
{
    foreach (var id in selected)
    {
        var e = doc.GetElement(id);
        if (e != null) outList.Add(probeElement(e));
    }
}
else
{
    var seen = new HashSet<long>();
    foreach (var ps in new FilteredElementCollector(doc).OfClass(typeof(PipingSystem)).Cast<PipingSystem>())
    {
        var st = ps.SystemType;
        if (st != PipeSystemType.SupplyHydronic && st != PipeSystemType.ReturnHydronic) continue;
        foreach (Element e in ps.PipingNetwork)
        {
            if (!(e is FamilyInstance)) continue;
            if (e.Category?.BuiltInCategory != BuiltInCategory.OST_MechanicalEquipment) continue;
            if (!seen.Add(e.Id.Value)) continue;
            outList.Add(probeElement(e));
            if (seen.Count >= 4) break;
        }
        if (seen.Count >= 4) break;
    }
}

// One electrical circuit: the panel-side connector and one device-side connector.
foreach (var es in new FilteredElementCollector(doc).OfClass(typeof(ElectricalSystem)).Cast<ElectricalSystem>())
{
    FamilyInstance panel = null;
    try { panel = es.BaseEquipment; } catch { }
    if (panel == null) continue;

    var d = new Dictionary<string, object>();
    d["circuit"] = es.Id.Value + ":" + es.Name;
    try { d["circuitSystemType"] = es.SystemType.ToString(); } catch (Exception ex) { d["circuitSystemType"] = "ERR " + ex.GetType().Name; }
    d["panel"] = panel.Id.Value + ":" + panel.Name;
    try
    {
        var bec = es.BaseEquipmentConnector;
        d["baseEquipmentConnector"] = bec == null
            ? "(null)"
            : $"c{bec.Id} {bec.ConnectorType} {bec.Domain} owner={bec.Owner.Id.Value} sys={(bec.MEPSystem == null ? "-" : bec.MEPSystem.Id.Value.ToString())}";
        if (bec != null)
        {
            try { d["baseEquipmentConnectorDir"] = bec.Direction.ToString(); } catch (Exception ex) { d["baseEquipmentConnectorDir"] = "ERR " + ex.GetType().Name; }
            try { d["baseEquipmentConnectorCs"] = bec.CoordinateSystem.BasisZ.ToString(); } catch (Exception ex) { d["baseEquipmentConnectorCs"] = "ERR " + ex.GetType().Name; }
        }
    }
    catch (Exception ex) { d["baseEquipmentConnector"] = "ERR " + ex.GetType().Name + ": " + ex.Message; }

    var devices = new List<string>();
    foreach (Element e in es.Elements)
    {
        var dfi = e as FamilyInstance;
        if (dfi == null) continue;
        var cs = dfi.MEPModel?.ConnectorManager?.Connectors;
        if (cs == null) continue;
        foreach (Connector c in cs)
        {
            long sysId = -1;
            try { sysId = c.MEPSystem == null ? -1 : c.MEPSystem.Id.Value; } catch { }
            if (sysId != es.Id.Value) continue;
            string dir; try { dir = c.Direction.ToString(); } catch (Exception ex) { dir = "ERR " + ex.GetType().Name; }
            string cs2; try { cs2 = c.CoordinateSystem.BasisZ.ToString(); } catch (Exception ex) { cs2 = "ERR " + ex.GetType().Name; }
            devices.Add($"{e.Id.Value}:{e.Category?.Name} c{c.Id} {c.ConnectorType} {c.Domain} dir={dir} csBasisZ={cs2}");
        }
        if (devices.Count >= 3) break;
    }
    d["deviceConnectors"] = devices;
    outList.Add(d);
    break;
}

return outList;
