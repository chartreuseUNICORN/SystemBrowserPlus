// rvtharness query snippet — where does Revit actually keep an element's level?
// Run from the repo root (hotreload.json is found by walking up):
//   rvtharness query --file tools\rvtharness-snippets\level-probe.cs --using Autodesk.Revit.DB.Plumbing --using Autodesk.Revit.DB.Mechanical
// Read-only: the shim runs it in a rolled-back sandbox transaction.
//
// Answers the LIVE-CHECK questions behind LevelResolver (src\SbPlus.Revit\Extraction\LevelResolver.cs):
//   - is Element.LevelId populated for pipes, fittings, mechanical equipment, plumbing fixtures?
//   - which of FAMILY_LEVEL_PARAM / INSTANCE_REFERENCE_LEVEL_PARAM / SCHEDULE_LEVEL_PARAM /
//     INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM actually HasValue on the families in this model?
//   - does FamilyInstance.Host carry the level for face-hosted devices?
//   - for an MEPCurve, does ReferenceLevel agree with LevelId?
//   - how far do Level.Elevation and Level.ProjectElevation diverge here (Elevation Base)?
//   - does the floor-below rule (highest level with ProjectElevation <= connector Z) put elements
//     on the storey a human would say they are on?
//
// Sources: the current selection if non-empty, otherwise one plumbing fixture, one piece of
// mechanical equipment and a few pipes found by category.
var outList = new List<object>();

// --- the level grid ---------------------------------------------------------------------
var levels = new List<Level>();
foreach (var l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
    levels.Add(l);
levels.Sort((a, b) => a.ProjectElevation.CompareTo(b.ProjectElevation));

var levelRows = new List<string>();
foreach (var l in levels)
    levelRows.Add($"{l.Id.Value}: \"{l.Name}\" elevation={l.Elevation:F4} projectElevation={l.ProjectElevation:F4} delta={(l.Elevation - l.ProjectElevation):F4}");
outList.Add(new Dictionary<string, object> { ["levels"] = levelRows });

Func<double, string> floorBelow = (double z) =>
{
    Level best = null;
    foreach (var l in levels)
    {
        if (l.ProjectElevation <= z) best = l;
        else break;
    }
    if (best == null) best = levels.Count > 0 ? levels[0] : null;
    return best == null ? "(no levels)" : $"{best.Name}@{best.ProjectElevation:F3}";
};

Func<Element, BuiltInParameter, string> probeParam = (Element e, BuiltInParameter bip) =>
{
    try
    {
        var p = e.get_Parameter(bip);
        if (p == null) return "(no param)";
        var id = p.AsElementId();
        var target = (id == null || id == ElementId.InvalidElementId) ? null : doc.GetElement(id);
        return $"hasValue={p.HasValue} id={(id == null ? "null" : id.Value.ToString())} -> {(target == null ? "-" : target.Name)}";
    }
    catch (Exception ex) { return "ERR " + ex.GetType().Name; }
};

Func<Element, object> probeElement = (Element e) =>
{
    var d = new Dictionary<string, object>();
    d["id"] = e.Id.Value;
    d["name"] = e.Name;
    d["cat"] = e.Category?.Name;
    d["type"] = e.GetType().Name;

    try
    {
        var id = e.LevelId;
        var lvl = (id == null || id == ElementId.InvalidElementId) ? null : doc.GetElement(id);
        d["LevelId"] = $"{(id == null ? "null" : id.Value.ToString())} -> {(lvl == null ? "-" : lvl.Name)}";
    }
    catch (Exception ex) { d["LevelId"] = "ERR " + ex.GetType().Name; }

    d["FAMILY_LEVEL_PARAM"] = probeParam(e, BuiltInParameter.FAMILY_LEVEL_PARAM);
    d["INSTANCE_REFERENCE_LEVEL_PARAM"] = probeParam(e, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
    d["SCHEDULE_LEVEL_PARAM"] = probeParam(e, BuiltInParameter.SCHEDULE_LEVEL_PARAM);
    d["INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM"] = probeParam(e, BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM);

    var fi = e as FamilyInstance;
    if (fi != null)
    {
        try
        {
            var host = fi.Host;
            if (host == null) d["Host"] = "(null)";
            else
            {
                var hid = host.LevelId;
                var hlvl = (hid == null || hid == ElementId.InvalidElementId) ? null : doc.GetElement(hid);
                d["Host"] = $"{host.Id.Value}:{host.Category?.Name} levelId={(hid == null ? "null" : hid.Value.ToString())} -> {(hlvl == null ? "-" : hlvl.Name)}";
            }
        }
        catch (Exception ex) { d["Host"] = "ERR " + ex.GetType().Name; }
        d["family"] = fi.Symbol?.FamilyName;
    }

    var curve = e as MEPCurve;
    if (curve != null)
    {
        try
        {
            var rl = curve.ReferenceLevel;
            d["ReferenceLevel"] = rl == null ? "(null)" : $"{rl.Id.Value}:{rl.Name} projectElevation={rl.ProjectElevation:F3}";
        }
        catch (Exception ex) { d["ReferenceLevel"] = "ERR " + ex.GetType().Name; }
        try { d["LevelOffset"] = curve.LevelOffset.ToString("F4"); }
        catch (Exception ex) { d["LevelOffset"] = "ERR " + ex.GetType().Name; }
    }

    // First physical connector Z — the geometry fallback's input.
    ConnectorSet cs = fi != null
        ? fi.MEPModel?.ConnectorManager?.Connectors
        : curve?.ConnectorManager?.Connectors;
    string zText = "(no connectors)";
    if (cs != null)
        foreach (Connector c in cs)
        {
            try
            {
                if (c.ConnectorType == ConnectorType.Logical) continue;
                var z = c.Origin.Z;
                zText = $"{z:F4} -> floorBelow={floorBelow(z)}";
                break;
            }
            catch (Exception ex) { zText = "ERR " + ex.GetType().Name; }
        }
    d["firstConnectorZ"] = zText;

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
    Action<BuiltInCategory, int> sample = (BuiltInCategory bic, int take) =>
    {
        int n = 0;
        foreach (var e in new FilteredElementCollector(doc)
                     .OfCategory(bic).WhereElementIsNotElementType())
        {
            outList.Add(probeElement(e));
            if (++n >= take) break;
        }
    };

    sample(BuiltInCategory.OST_PlumbingFixtures, 2);
    sample(BuiltInCategory.OST_MechanicalEquipment, 2);
    sample(BuiltInCategory.OST_PipeCurves, 3);
    sample(BuiltInCategory.OST_PipeFitting, 2);
    sample(BuiltInCategory.OST_DuctCurves, 2);
    sample(BuiltInCategory.OST_ElectricalFixtures, 2);
}

return outList;
