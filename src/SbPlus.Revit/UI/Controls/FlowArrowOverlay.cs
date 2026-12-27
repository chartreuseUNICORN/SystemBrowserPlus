using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using Panel = System.Windows.Controls.Panel;

namespace SbPlus.Revit.UI.Controls;

/// <summary>
/// Draws the flow arrows in the middle of the lines. Lives on the viewer's canvas and reads lines
/// and colours from the graph each time it draws, so it only has to be invalidated to follow them.
/// </summary>
internal sealed class FlowArrowOverlay : FrameworkElement
{
    private readonly Graph _graph;

    private FlowArrowOverlay(Graph graph)
    {
        _graph = graph;
        // Clicks and hovering go to the line underneath.
        IsHitTestVisible = false;
        Panel.SetZIndex(this, 1000);
    }

    public static FlowArrowOverlay AddTo(Canvas canvas, Graph graph)
    {
        var overlay = new FlowArrowOverlay(graph);
        canvas.Children.Add(overlay);
        return overlay;
    }

    protected override void OnRender(DrawingContext dc)
    {
        foreach (var arrow in FlowArrows.Of(_graph))
        {
            var color = arrow.Edge.Attr.Color;
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B));
            brush.Freeze();

            var shape = new StreamGeometry();
            using (var context = shape.Open())
            {
                context.BeginFigure(At(arrow.Tip), isFilled: true, isClosed: true);
                context.LineTo(At(arrow.Left), isStroked: false, isSmoothJoin: false);
                context.LineTo(At(arrow.Right), isStroked: false, isSmoothJoin: false);
            }

            shape.Freeze();
            dc.DrawGeometry(brush, null, shape);
        }
    }

    private static System.Windows.Point At(Microsoft.Msagl.Core.Geometry.Point p) => new(p.X, p.Y);
}
