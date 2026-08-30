using Autodesk.Revit.DB;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Classifies Revit elements into <see cref="NodeKind"/> values and determines
/// which elements are "significant" (i.e. graph nodes) versus run geometry.
/// </summary>
public static class NodeClassifier
{
    public static NodeKind Classify(Element element, int connectedConnectorCount)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;

        return catId switch
        {
            BuiltInCategory.OST_MechanicalEquipment => NodeKind.Equipment,
            BuiltInCategory.OST_PlumbingFixtures => NodeKind.Equipment,
            BuiltInCategory.OST_Sprinklers => NodeKind.Terminal,
            BuiltInCategory.OST_PipeAccessory => NodeKind.InlineComponent,
            BuiltInCategory.OST_PipeFitting when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_PipeFitting => NodeKind.InlineComponent, // 2-connector fitting
            _ => NodeKind.Equipment // fallback
        };
    }

    public static bool IsSignificantNode(Element element, int connectedConnectorCount)
    {
        // Significant = creates a node in the graph (not part of a run)
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId switch
        {
            BuiltInCategory.OST_PipeCurves => false,      // pipe segment = run geometry
            BuiltInCategory.OST_PipeFitting when connectedConnectorCount <= 2 => false,  // elbow/coupling = run geometry
            BuiltInCategory.OST_PipeAccessory => false,    // valve = inline component ON an edge
            BuiltInCategory.OST_PipeInsulations => false,  // skip insulation
            _ => true  // equipment, terminals, junctions (3+ connector fittings), etc.
        };
    }

    public static bool IsInlineComponent(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId == BuiltInCategory.OST_PipeAccessory;
        // PipeAccessory = valves, strainers, instruments
        // Do NOT include OST_PipeFitting here — elbows and couplings are just run geometry
    }

    public static bool IsRunSegment(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId == BuiltInCategory.OST_PipeCurves;
    }

    public static bool ShouldSkip(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId is BuiltInCategory.OST_PipeInsulations;
    }
}
