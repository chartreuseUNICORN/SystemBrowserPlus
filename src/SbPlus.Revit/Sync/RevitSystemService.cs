using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

public static class RevitSystemService
{
    public static List<SystemInfo> EnumerateSystems(Document doc)
    {
        var systems = new List<SystemInfo>();

        foreach (var ps in new FilteredElementCollector(doc)
                     .OfClass(typeof(PipingSystem))
                     .Cast<PipingSystem>())
        {
            systems.Add(new SystemInfo(ps.Id.Value, ps.Name ?? "Unnamed", Discipline.Piping));
        }

        foreach (var ms in new FilteredElementCollector(doc)
                     .OfClass(typeof(MechanicalSystem))
                     .Cast<MechanicalSystem>())
        {
            systems.Add(new SystemInfo(ms.Id.Value, ms.Name ?? "Unnamed", Discipline.Duct));
        }

        foreach (var es in new FilteredElementCollector(doc)
                     .OfClass(typeof(ElectricalSystem))
                     .Cast<ElectricalSystem>())
        {
            systems.Add(new SystemInfo(es.Id.Value, es.Name ?? "Unnamed", Discipline.Electrical));
        }

        systems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return systems;
    }

    public static SystemGraph? ExtractSystem(Document doc, long systemId)
    {
        var element = doc.GetElement(new ElementId(systemId));
        if (element is not MEPSystem system)
            return null;

        if (system is PipingSystem pipingSystem)
        {
            var extractor = new PipingExtractor();
            return extractor.Extract(pipingSystem, doc);
        }

        return null;
    }
}
