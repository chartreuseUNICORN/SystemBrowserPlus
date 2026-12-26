using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

public static class NodeSymbolCatalog
{
    private static readonly Dictionary<NodeKind, NodeSymbolConfig> Defaults = new()
    {
        [NodeKind.Equipment] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            FillColor = new SymbolColor(230, 230, 250),
            Label = new LabelDef
            {
                Format = "([ElementId])\\n{Mark}",
                FallbackFormat = "([ElementId])",
            },
        },
        [NodeKind.Terminal] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            FillColor = new SymbolColor(255, 248, 220),
            Label = new LabelDef
            {
                Format = "([ElementId])\\n{TypeMark}",
                FallbackFormat = "([ElementId])",
            },
        },
        [NodeKind.InlineComponent] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            Label = new LabelDef { Format = "([ElementId])" },
        },
        [NodeKind.Junction] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Diamond,
            FillColor = SymbolColor.Black,
            OutlineColor = SymbolColor.Black,
            LabelMargin = 2,
            SymbolOnly = true,
            Label = new LabelDef { Visible = false, FontSize = 0.01 },
        },
        [NodeKind.Segment] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Circle,
            FillColor = SymbolColor.Gray,
            OutlineColor = SymbolColor.DarkGray,
            LabelMargin = 4,
            Label = new LabelDef { Visible = false, FontSize = 1 },
        },
        [NodeKind.Apparatus] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            FillColor = new SymbolColor(176, 224, 230),
            Label = new LabelDef
            {
                Format = "([ElementId])\\n{Mark}",
                FallbackFormat = "([ElementId])",
            },
        },
        [NodeKind.Panel] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            FillColor = new SymbolColor(70, 130, 180),
            OutlineColor = new SymbolColor(50, 100, 150),
            Label = new LabelDef
            {
                Format = "[Name]\\n{Mark}",
                FallbackFormat = "[Name]",
            },
        },
        // Spares, spaces and grouped loads: text standing in for something with no single element.
        [NodeKind.CircuitSummary] = new NodeSymbolConfig
        {
            Shape = SymbolShape.Box,
            OutlineColor = SymbolColor.Gray,
            Label = new LabelDef { Format = "[Name]" },
        },
        [NodeKind.Interface] = new NodeSymbolConfig
        {
            Shape = SymbolShape.DoubleCircle,
            FillColor = new SymbolColor(220, 220, 220),
            Label = new LabelDef { Format = "[Name]" },
        },
    };

    private static readonly NodeSymbolConfig Fallback = new()
    {
        Shape = SymbolShape.Box,
        Label = new LabelDef { Format = "[Name]" },
    };

    /// <summary>
    /// Shape/colour layer applied on top of the kind default for nodes that play a
    /// role in a process loop, so the three columns of the ProcessLoop layout are
    /// distinguishable at a glance. Category overrides still win over these.
    /// </summary>
    private static readonly Dictionary<NodeRole, RoleSymbolOverride> RoleOverrides = new()
    {
        // Heat transfer: warm fill in the same pastel family as the Equipment default.
        [NodeRole.HeatTransfer] = new RoleSymbolOverride(
            SymbolShape.Box,
            new SymbolColor(250, 214, 190),
            new SymbolColor(180, 100, 60)),
        // Pumps: circular, matching the cool tone used for Apparatus.
        [NodeRole.Pump] = new RoleSymbolOverride(
            SymbolShape.Circle,
            new SymbolColor(176, 224, 230),
            new SymbolColor(70, 130, 180)),
        // Loads: rounded box in the warm neutral used for Terminal.
        [NodeRole.Load] = new RoleSymbolOverride(
            SymbolShape.RoundedBox,
            new SymbolColor(255, 248, 220),
            new SymbolColor(190, 160, 90)),
    };

    public static NodeSymbolConfig Get(NodeKind kind) =>
        Defaults.GetValueOrDefault(kind, Fallback);

    /// <summary>
    /// The role layer for <paramref name="role"/>, or null when the role carries no
    /// styling of its own (<see cref="NodeRole.None"/>).
    /// </summary>
    public static RoleSymbolOverride? GetRoleOverride(NodeRole role) =>
        RoleOverrides.TryGetValue(role, out var over) ? over : null;
}
