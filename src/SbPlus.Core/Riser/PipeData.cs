using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Riser;

/// <summary>
/// Metadata the extractor records for the riser layout. Lengths and heights are in feet,
/// Revit's internal unit; sizes and flows are already formatted in the project's units.
/// </summary>
public static class PipeData
{
    /// <summary>On an edge: <see cref="Supply"/> or <see cref="Return"/>.</summary>
    public const string Side = "Side";
    public const string Supply = "Supply";
    public const string Return = "Return";

    /// <summary>On any node: name and project elevation of the level it belongs to.</summary>
    public const string Level = "Level";
    public const string LevelElevation = "LevelElevation";
    /// <summary>On any node: how its level was found, one of <see cref="LevelSources"/>. For diagnostics.</summary>
    public const string LevelSource = "LevelSource";

    /// <summary>On pipes and equipment: elevation of the centre or of the connectors.</summary>
    public const string Z = "Z";
    /// <summary>On pipes: centreline length.</summary>
    public const string Length = "Length";
    /// <summary>On pipes: difference in height between the two ends, never negative.</summary>
    public const string Rise = "Rise";
    public const string Size = "Size";
    /// <summary>On equipment: flow, as text.</summary>
    public const string Flow = "Flow";

    /// <summary>Keys that only serve the layout, so tooltips leave them out.</summary>
    public static bool IsInternal(string key) => key is Z or Length or Rise or LevelElevation or LevelSource
        or DuctTreeLayout.TapConnectorKey;

    /// <summary>
    /// Adds one stretch of pipe to the metadata of an edge that stands for several. Lengths and
    /// rises add up; the rest keeps the first value.
    /// </summary>
    public static void AddPiece(Dictionary<string, object?> metadata, IReadOnlyDictionary<string, object?> piece)
    {
        foreach (var (key, value) in piece)
        {
            if (key is Length or Rise)
                metadata[key] = (Number(metadata, key) ?? 0) + (Number(piece, key) ?? 0);
            else
                metadata.TryAdd(key, value);
        }
    }

    internal static double? Number(IReadOnlyDictionary<string, object?> metadata, string key) =>
        metadata.GetValueOrDefault(key) switch
        {
            double d => d,
            int i => i,
            long l => l,
            _ => null,
        };

    internal static string? Text(IReadOnlyDictionary<string, object?> metadata, string key) =>
        metadata.GetValueOrDefault(key) as string is { Length: > 0 } s ? s : null;

    /// <summary>
    /// The floor a hydronic riser drawing puts a node on, or null. Every node may carry a level,
    /// but that drawing's rules are written for piped equipment only. The extractor marks it with
    /// <see cref="Z"/>, which equipment merged in from a duct system does not have.
    /// </summary>
    internal static (string Name, double Elevation)? EquipmentFloor(SysNode node) =>
        node.Kind == NodeKind.Equipment && node.Metadata.ContainsKey(Z) && Text(node.Metadata, Level) is { } name
            ? (name, Number(node.Metadata, LevelElevation) ?? 0)
            : null;

    /// <summary>
    /// The label of a component on a riser drawing: its tag, then its flow. Equipment in the plant
    /// also names its level, because the plant is drawn at the bottom wherever it really is.
    /// </summary>
    /// <param name="label">The label from the normal rules, kept when the user wrote its pattern.</param>
    public static string Label(SysNode node, string label, DisciplineSettings settings)
    {
        var isCustom = node.Category is not null
            && settings.CategoryOverrides.TryGetValue(node.Category, out var own) && own.LabelFormat is not null;
        if (isCustom) return label;

        var tag = Text(node.Metadata, "Mark");
        if (node.Role == NodeRole.None) return node.Kind == NodeKind.Apparatus ? tag ?? " " : label;

        label = tag ?? node.Name ?? label;
        if (Text(node.Metadata, Flow) is { } flow) label += "\n" + flow;
        if (node.Role == NodeRole.HeatTransfer && EquipmentFloor(node) is { } floor) label += "\n" + floor.Name;
        return label;
    }
}
