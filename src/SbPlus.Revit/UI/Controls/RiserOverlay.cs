using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Riser;
using Brush = System.Windows.Media.Brush;
using Panel = System.Windows.Controls.Panel;
using Color = System.Windows.Media.Color;
using FormattedText = System.Windows.Media.FormattedText;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace SbPlus.Revit.UI.Controls;

/// <summary>
/// The parts of a riser drawing the MSAGL viewer knows nothing about. One instance goes behind the
/// pipes (floor lines), one in front of them (breaks where lines cross, pipe sizes; hydronic only).
/// Lives on the viewer's canvas, whose Y axis points up.
/// </summary>
internal sealed class RiserOverlay : FrameworkElement
{
    private readonly Action<DrawingContext> _draw;

    private RiserOverlay(Action<DrawingContext> draw, bool behind)
    {
        _draw = draw;
        IsHitTestVisible = false;
        // The viewer keeps its background at -1; a later child at the same depth covers it.
        Panel.SetZIndex(this, behind ? -1 : 1000);
    }

    /// <summary>Adds both layers and returns the one in front, which has to follow line colours.</summary>
    public static RiserOverlay AddTo(Canvas canvas, RiserDiagram diagram, DrawingPalette palette)
    {
        var front = new RiserOverlay(dc => DrawFront(dc, diagram, palette), behind: false);
        canvas.Children.Add(new RiserOverlay(dc => DrawFloors(dc, diagram.Floors, palette), behind: true));
        canvas.Children.Add(front);
        return front;
    }

    /// <summary>Adds the floor lines of a plan and returns their layer, which has to follow a drag.</summary>
    public static RiserOverlay AddTo(Canvas canvas, ConstructivePlan plan, DrawingPalette palette)
    {
        var floors = new RiserOverlay(dc => DrawFloors(dc, plan.Floors, palette), behind: true);
        canvas.Children.Add(floors);
        return floors;
    }

    protected override void OnRender(DrawingContext dc) => _draw(dc);

    private static void DrawFloors(DrawingContext dc, IReadOnlyList<FloorLine> floors, DrawingPalette palette)
    {
        var pen = Pen(ToBrush(palette.MapLine(FloorColor)), 0.8);
        var textBrush = ToBrush(palette.MapText(TextColor));
        foreach (var floor in floors)
        {
            dc.DrawLine(pen, new Point(floor.Left, floor.Y), new Point(floor.Right, floor.Y));
            var name = Text(floor.Name, RiserDiagram.FloorTextHeight, textBrush);
            DrawText(dc, name, floor.Left + name.Width / 2, floor.Y + RiserDiagram.FloorTextHeight * 0.7);
        }
    }

    private static void DrawFront(DrawingContext dc, RiserDiagram diagram, DrawingPalette palette)
    {
        const double half = RiserDiagram.GapLength / 2;
        var background = ToBrush(palette.Background);
        var textBrush = ToBrush(palette.MapText(TextColor));
        foreach (var crossing in diagram.Crossings)
        {
            double x = crossing.At.X, y = crossing.At.Y;
            var wide = crossing.Under.Attr.LineWidth + 2;
            dc.DrawRectangle(background, null, new Rect(x - wide / 2, y - half, wide, 2 * half));

            // The graph is already in the colors it is shown with.
            var pen = Pen(ToBrush(crossing.Over.Attr.Color), crossing.Over.Attr.LineWidth);
            dc.DrawLine(pen, new Point(x - wide / 2 - 0.5, y), new Point(x + wide / 2 + 0.5, y));
        }

        foreach (var text in diagram.Texts)
            DrawText(dc, Text(text.Text, RiserDiagram.SizeTextHeight, textBrush), text.Center.X, text.Center.Y);
    }

    private static void DrawText(DrawingContext dc, FormattedText text, double x, double y)
    {
        dc.PushTransform(new ScaleTransform(1, -1, x, y));
        dc.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
        dc.Pop();
    }

    private static FormattedText Text(string text, double height, Brush brush) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Arial"), height, brush, 1);

    private static readonly Microsoft.Msagl.Drawing.Color FloorColor = Parse(RiserSvg.FloorColor);
    private static readonly Microsoft.Msagl.Drawing.Color TextColor = Parse(RiserSvg.TextColor);

    private static Microsoft.Msagl.Drawing.Color Parse(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        return new Microsoft.Msagl.Drawing.Color(color.A, color.R, color.G, color.B);
    }

    private static Brush ToBrush(Microsoft.Msagl.Drawing.Color c) => Frozen(Color.FromArgb(c.A, c.R, c.G, c.B));

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen Pen(Brush brush, double width)
    {
        var pen = new Pen(brush, width);
        pen.Freeze();
        return pen;
    }
}
