using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

public interface ISystemExtractor
{
    SystemGraph Extract(MEPSystem system, Document doc);
}
