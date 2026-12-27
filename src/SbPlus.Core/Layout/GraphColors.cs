using Microsoft.Msagl.Drawing;

namespace SbPlus.Core.Layout;

/// <summary>
/// Remembers the paper colors of a graph, so that it can be shown in a palette and put back for an
/// export. Create it while the graph still has its paper colors. Component symbols keep theirs on
/// <see cref="Symbols.SymbolPlacement"/> and are mapped where they are drawn.
/// </summary>
public sealed class GraphColors
{
    private readonly List<Action<DrawingPalette>> _apply = [];

    public GraphColors(Graph graph)
    {
        Graph = graph;
        foreach (var node in graph.Nodes)
        {
            var (line, fill, text) = (node.Attr.Color, node.Attr.FillColor, node.Label?.FontColor);
            _apply.Add(palette =>
            {
                node.Attr.Color = palette.MapLine(line);
                node.Attr.FillColor = palette.MapFill(fill);
                if (text is { } color) node.Label!.FontColor = palette.MapText(color);
            });
        }

        foreach (var edge in graph.Edges)
        {
            var (line, text) = (edge.Attr.Color, edge.Label?.FontColor);
            _apply.Add(palette =>
            {
                edge.Attr.Color = palette.MapLine(line);
                if (text is { } color) edge.Label!.FontColor = palette.MapText(color);
            });
        }
    }

    public Graph Graph { get; }

    public void Apply(DrawingPalette palette)
    {
        Graph.Attr.BackgroundColor = palette.Background;
        foreach (var apply in _apply) apply(palette);
    }
}
