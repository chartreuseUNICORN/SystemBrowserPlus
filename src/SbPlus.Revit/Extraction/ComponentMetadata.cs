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
        metadata[SymbolResolver.FamilyTypeKey] = ((FamilyInstance)element).Symbol.Name;
        if (element.Category is { } category)
        {
            var (outline, fill) = ObjectStyles(category);
            if (outline is not null) metadata[SymbolResolver.StyleOutlineKey] = outline;
            if (fill is not null) metadata[SymbolResolver.StyleFillKey] = fill;
        }

        if (EmbeddedSymbolOf(((FamilyInstance)element).Symbol) is { } symbol)
            metadata[SymbolResolver.EmbeddedSymbolKey] = symbol;

        // Undefined and non-MEP families carry no usable value; the family name decides then.
        var part = family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger();
        if (part is { } value && Enum.IsDefined(typeof(PartType), value) && (PartType)value != PartType.Undefined)
            metadata[SymbolResolver.PartTypeKey] = ((PartType)value).ToString();

        if (WideConnector(element) is { } wide)
            metadata[SymbolResolver.WideConnectorKey] = wide;

        if (AirSystem(element) is { } air)
            metadata[SymbolResolver.AirSystemKey] = air;

        if (TypeImageFile(element) is { } image)
            metadata[SymbolResolver.TypeImageKey] = image;
        return metadata;
    }

    /// <summary>
    /// The colours of a category in Object Styles as "#RRGGBB": its line colour, and the colour its
    /// material is shaded with. Null for what it does not have.
    /// </summary>
    internal static (string? Outline, string? Fill) ObjectStyles(Category category)
    {
        string? outline = null, fill = null;
        try
        {
            if (category.LineColor is { IsValid: true } line) outline = Hex(line);
            if (category.Material is { } material && ShadedColor(material) is { } shaded) fill = Hex(shaded);
        }
        catch (Exception ex)
        {
            // The symbol keeps its default colours.
            DebugLog.Write("ComponentMetadata", $"Object style of {category.Name} not read: {ex.Message}");
        }

        return (outline, fill);

        static string Hex(Color c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
    }

    /// <summary>The shading colour, or the render colour when the material is set to use that for shading.</summary>
    private static Color? ShadedColor(Material material)
    {
        if (material.UseRenderAppearanceForShading
            && material.Document.GetElement(material.AppearanceAssetId) is AppearanceAssetElement appearance
            && RenderColor(appearance) is { } render)
            return render;
        return material.Color is { IsValid: true } shading ? shading : null;
    }

    /// <summary>
    /// Kept for one extraction only: reading an asset is slow and a system has many components, but
    /// nothing tells whether an asset was edited since.
    /// </summary>
    private static readonly Dictionary<(Document, ElementId), Color?> RenderColors = [];

    /// <summary>Like the colours: long texts, and mostly few types with many components.</summary>
    private static readonly Dictionary<(Document, ElementId), string?> EmbeddedSymbols = [];

    /// <summary>Called when an extraction starts, so that it sees materials and types as they are now.</summary>
    public static void Forget()
    {
        RenderColors.Clear();
        EmbeddedSymbols.Clear();
    }

    /// <summary>The symbol the family type carries, or null. Not looked for unless the setting is on.</summary>
    private static string? EmbeddedSymbolOf(FamilySymbol type)
    {
        if (SystemBrowserPlusApp.Settings?.Current.UseFamilySymbols != true) return null;
        var key = (type.Document, type.Id);
        return EmbeddedSymbols.TryGetValue(key, out var known) ? known : EmbeddedSymbols[key] = EmbeddedSymbolParameter.Read(type);
    }

    private static Color? RenderColor(AppearanceAssetElement appearance)
    {
        var key = (appearance.Document, appearance.Id);
        if (RenderColors.TryGetValue(key, out var known)) return known;
        var color = appearance.GetRenderingAsset().FindByName("generic_diffuse") is Autodesk.Revit.DB.Visual.AssetPropertyDoubleArray4d diffuse
            && diffuse.GetValueAsColor() is { IsValid: true } render ? render : null;
        return RenderColors[key] = color;
    }

    /// <summary>
    /// The connector at the wide end of a tapered two-ended fitting: the one that sits on the side
    /// of another duct or pipe, otherwise the larger one. Null when the ends are alike.
    /// </summary>
    private static int? WideConnector(Element element)
    {
        if (element.Category?.BuiltInCategory is not (BuiltInCategory.OST_DuctFitting or BuiltInCategory.OST_PipeFitting))
            return null;

        try
        {
            var ends = ((FamilyInstance)element).MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType != ConnectorType.Logical).ToList();
            if (ends is not { Count: 2 }) return null;

            var onSide = ends.Where(c => c.AllRefs.Cast<Connector>()
                .Any(r => r.ConnectorType == ConnectorType.Curve && r.Owner.Id != element.Id)).ToList();
            if (onSide.Count == 1) return onSide[0].Id;

            double first = Area(ends[0]), second = Area(ends[1]);
            if (Math.Abs(first - second) < 1e-6 * Math.Max(first, second)) return null;
            return (first > second ? ends[0] : ends[1]).Id;
        }
        catch (Exception ex)
        {
            // Without it the symbol is only drawn facing an arbitrary way.
            DebugLog.Write("ComponentMetadata", $"Ends of {element.Id.Value} not read: {ex.Message}");
            return null;
        }
    }

    /// <summary>Whether an air terminal supplies, returns or exhausts, from its duct connector.</summary>
    private static string? AirSystem(Element element)
    {
        if (element.Category?.BuiltInCategory is not BuiltInCategory.OST_DuctTerminal) return null;

        try
        {
            return ((FamilyInstance)element).MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                .FirstOrDefault(c => c.Domain == Domain.DomainHvac)?.DuctSystemType.ToString();
        }
        catch (Exception ex)
        {
            // The family name decides then.
            DebugLog.Write("ComponentMetadata", $"Air system of {element.Id.Value} not read: {ex.Message}");
            return null;
        }
    }

    private static double Area(Connector connector) => connector.Shape == ConnectorProfileType.Round
        ? Math.PI * connector.Radius * connector.Radius
        : connector.Width * connector.Height;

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
