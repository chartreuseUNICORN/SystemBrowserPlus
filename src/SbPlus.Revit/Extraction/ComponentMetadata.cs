using System.IO;
using Autodesk.Revit.DB;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;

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

        if (TypeImageFile(element) is { } image)
            metadata[SymbolResolver.TypeImageKey] = image;
        return metadata;
    }

    /// <summary>
    /// Copies the type image to a temporary PNG, once per image version, because the picture is
    /// drawn after extraction, when the model may no longer be read.
    /// </summary>
    private static string? TypeImageFile(Element element)
    {
        try
        {
            var doc = element.Document;
            if (doc.GetElement(element.GetTypeId())?.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_IMAGE)?.AsElementId()
                    is not { } id || doc.GetElement(id) is not ImageType image)
                return null;

            var folder = Path.Combine(Path.GetTempPath(), "SystemBrowserPlus", "type-images");
            var path = Path.Combine(folder, $"{image.UniqueId}-{image.VersionGuid:N}.png");
            if (File.Exists(path)) return path;

            Directory.CreateDirectory(folder);
            using var bitmap = image.GetImage();
            if (bitmap is null) return null;
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            return path;
        }
        catch (Exception ex)
        {
            // A missing picture must not stop the extraction.
            DebugLog.Write("ComponentMetadata", $"Type image of {element.Id.Value} not read: {ex.Message}");
            return null;
        }
    }
}
