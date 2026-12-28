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
            BuiltInCategory.OST_DuctTerminal => NodeKind.Terminal,
            BuiltInCategory.OST_PipeCurves when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_PipeCurves => NodeKind.Segment,
            BuiltInCategory.OST_DuctCurves when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_DuctCurves => NodeKind.Segment,
            BuiltInCategory.OST_FlexDuctCurves when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_FlexDuctCurves => NodeKind.Segment,
            BuiltInCategory.OST_FlexPipeCurves when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_FlexPipeCurves => NodeKind.Segment,
            BuiltInCategory.OST_PipeAccessory => NodeKind.Apparatus,
            BuiltInCategory.OST_DuctAccessory => NodeKind.Apparatus,
            BuiltInCategory.OST_PipeFitting when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_PipeFitting => NodeKind.InlineComponent,
            BuiltInCategory.OST_DuctFitting when connectedConnectorCount >= 3 => NodeKind.Junction,
            BuiltInCategory.OST_DuctFitting => NodeKind.InlineComponent,
            _ => NodeKind.Apparatus
        };
    }

    public static bool IsSignificantNode(Element element, int connectedConnectorCount)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId switch
        {
            BuiltInCategory.OST_PipeCurves when connectedConnectorCount >= 3 => true,
            BuiltInCategory.OST_PipeCurves => false,
            BuiltInCategory.OST_DuctCurves when connectedConnectorCount >= 3 => true,
            BuiltInCategory.OST_DuctCurves => false,
            BuiltInCategory.OST_FlexDuctCurves when connectedConnectorCount >= 3 => true,
            BuiltInCategory.OST_FlexDuctCurves => false,
            BuiltInCategory.OST_FlexPipeCurves when connectedConnectorCount >= 3 => true,
            BuiltInCategory.OST_FlexPipeCurves => false,
            BuiltInCategory.OST_PipeFitting when connectedConnectorCount <= 2 => false,
            BuiltInCategory.OST_DuctFitting when connectedConnectorCount <= 2 => false,
            BuiltInCategory.OST_PipeAccessory => false,
            BuiltInCategory.OST_DuctAccessory => false,
            BuiltInCategory.OST_PipeInsulations => false,
            BuiltInCategory.OST_DuctInsulations => false,
            BuiltInCategory.OST_DuctLinings => false,
            _ => true
        };
    }

    public static bool IsInlineComponent(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId is BuiltInCategory.OST_PipeAccessory or BuiltInCategory.OST_DuctAccessory;
    }

    public static bool IsRunSegment(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId is BuiltInCategory.OST_PipeCurves
            or BuiltInCategory.OST_DuctCurves
            or BuiltInCategory.OST_FlexDuctCurves
            or BuiltInCategory.OST_FlexPipeCurves;
    }

    public static bool ShouldSkip(Element element)
    {
        var catId = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return catId is BuiltInCategory.OST_PipeInsulations
            or BuiltInCategory.OST_DuctInsulations
            or BuiltInCategory.OST_DuctLinings;
    }
}
