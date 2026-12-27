using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.WpfGraphControl;
using SbPlus.Core.Selection;
using Panel = System.Windows.Controls.Panel;
using Pen = System.Windows.Media.Pen;

namespace SbPlus.Revit.UI.Controls;

/// <summary>
/// Draws a border around every component that is selected in Revit, and colours the points on a
/// selected pipe or duct; the pane colours its lines. A border shows on any symbol,
/// where a fill is lost on the ones that are only lines, such as duct elbows and pipe tees.
/// Lives on the viewer's canvas and reads positions from the graph each time it draws.
/// </summary>
internal sealed class SelectionOverlay : FrameworkElement
{
    // In drawing units, but the border never gets thinner than this on screen either.
    private const double BorderWidth = 2;
    private const double Gap = 3;

    /// <summary>Width of a selected line.</summary>
    public const double LineWidth = 3;

    private readonly GraphViewer _viewer;
    private readonly Graph _graph;
    private SelectionMarks? _marks;
    private System.Windows.Media.Color _color;
    private double _drawnWidth;

    private SelectionOverlay(GraphViewer viewer, Graph graph)
    {
        _viewer = viewer;
        _graph = graph;
        IsHitTestVisible = false;
        // In front of the symbols and the riser drawing's own front layer.
        Panel.SetZIndex(this, 1001);
        viewer.ViewChangeEvent += (_, _) =>
        {
            // Panning moves the canvas; only a zoom can change the border's width.
            if (HasSelection && CurrentWidth() != _drawnWidth) InvalidateVisual();
        };
    }

    public static SelectionOverlay AddTo(Canvas canvas, GraphViewer viewer, Graph graph)
    {
        var overlay = new SelectionOverlay(viewer, graph);
        canvas.Children.Add(overlay);
        return overlay;
    }

    public bool HasSelection => _marks is not null;

    public void Show(SelectionMarks? marks, Microsoft.Msagl.Drawing.Color color)
    {
        _marks = marks;
        _color = System.Windows.Media.Color.FromRgb(color.R, color.G, color.B);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        _drawnWidth = CurrentWidth();
        if (_marks is null) return;

        var brush = new SolidColorBrush(_color);
        brush.Freeze();
        var pen = new Pen(brush, _drawnWidth);
        pen.Freeze();
        var reach = Gap + _drawnWidth / 2;

        foreach (var node in _graph.Nodes)
        {
            var isRunPoint = _marks.RunPoints.Contains(node.Id);
            if (!isRunPoint && !_marks.Components.Contains(node.Id)) continue;
            if (node.GeometryNode?.BoundaryCurve is null) continue;

            var box = node.GeometryNode.BoundingBox;
            var frame = new Rect(box.Left, box.Bottom, box.Width, box.Height);
            if (isRunPoint)
            {
                DrawRunPoint(dc, brush, frame);
                continue;
            }

            frame.Inflate(reach, reach);
            dc.DrawRoundedRectangle(null, pen, frame, Gap, Gap);
        }
    }

    /// <summary>Continues the coloured line: along a piece of pipe or duct, or over a tap's dot.</summary>
    private static void DrawRunPoint(DrawingContext dc, System.Windows.Media.Brush brush, Rect frame)
    {
        double x = frame.X + frame.Width / 2, y = frame.Y + frame.Height / 2;
        var half = LineWidth / 2;
        if (frame.Width > frame.Height * 1.5)
            dc.DrawRectangle(brush, null, new Rect(frame.X, y - half, frame.Width, LineWidth));
        else if (frame.Height > frame.Width * 1.5)
            dc.DrawRectangle(brush, null, new Rect(x - half, frame.Y, LineWidth, frame.Height));
        else
            dc.DrawEllipse(brush, null, new System.Windows.Point(x, y), frame.Width / 2, frame.Height / 2);
    }

    private double CurrentWidth()
    {
        var scale = Math.Abs(_viewer.Transform[0, 0]);
        return scale > 0 ? Math.Max(BorderWidth, BorderWidth / scale) : BorderWidth;
    }
}
