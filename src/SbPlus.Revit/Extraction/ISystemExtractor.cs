using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

public interface ISystemExtractor
{
    /// <summary>
    /// Builds the graph for a system. <paramref name="roles"/> maps element id →
    /// <see cref="NodeRole"/> (from <c>HydronicRoleClassifier</c>); when supplied it
    /// stamps node roles and drives root selection. Extractors that have no concept of
    /// hydronic roles ignore it.
    /// </summary>
    SystemGraph Extract(MEPSystem system, Document doc, IReadOnlyDictionary<long, NodeRole>? roles = null);
}
