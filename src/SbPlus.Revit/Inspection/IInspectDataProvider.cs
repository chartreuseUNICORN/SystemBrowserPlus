using Autodesk.Revit.DB;
using SbPlus.Core.Inspection;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Inspection;

public interface IInspectDataProvider
{
    Discipline Discipline { get; }
    InspectData? GetInspectData(Element element, Document doc);
    InspectData? GetInspectData(Element element, Document doc, IReadOnlyDictionary<string, object?>? metadata)
        => GetInspectData(element, doc);
}
