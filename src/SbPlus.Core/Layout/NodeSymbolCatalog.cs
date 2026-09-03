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
            LabelMargin = 4,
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

    public static NodeSymbolConfig Get(NodeKind kind) =>
        Defaults.GetValueOrDefault(kind, Fallback);
}
