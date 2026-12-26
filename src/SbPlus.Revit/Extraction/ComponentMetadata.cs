using Autodesk.Revit.DB;
using SbPlus.Core.Symbols;

namespace SbPlus.Revit.Extraction;

/// <summary>Records what the schematic symbol of a component is chosen from.</summary>
internal static class ComponentMetadata
{
    /// <summary>Adds the family name and part type of a family instance; other elements are left as they are.</summary>
    public static Dictionary<string, object?>? AddTo(Dictionary<string, object?>? metadata, Element element)
    {
        if (element is not FamilyInstance { Symbol.Family: { } family })
            return metadata;

        metadata ??= new();
        metadata[SymbolResolver.FamilyKey] = family.Name;

        // Undefined and non-MEP families carry no usable value; the family name decides then.
        var part = family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger();
        if (part is { } value && Enum.IsDefined(typeof(PartType), value) && (PartType)value != PartType.Undefined)
            metadata[SymbolResolver.PartTypeKey] = ((PartType)value).ToString();
        return metadata;
    }
}
