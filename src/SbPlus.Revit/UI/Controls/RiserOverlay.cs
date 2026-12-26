using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
/// pipes (floor lines), one in front of them (breaks where lines cross, pipe sizes). Lives on the
/// viewer's canvas, whose Y axis points up.
/// </summary>
internal sealed class RiserOverlay : FrameworkElement
{
    private readonly RiserDiagram _diagram;
    private readonly bool _behind;

    private RiserOverlay(RiserDiagram diagram, bool behind)
    {
        _diagram = diagram;
        _behind = behind;
        IsHitTestVisible = false;
        // The viewer keeps its white background at -1; a later child at the same depth covers it.
        Panel.SetZIndex(this, behind ? -1 : 1000);
    }

    /// <summary>Adds both layers and returns the one in front, which has to follow line colours.</summary>
    public static RiserOverlay AddTo(Canvas canvas, RiserDiagram diagram)
    {
        var front = new RiserOverlay(diagram, behind: false);
        canvas.Children.Add(new RiserOverlay(diagram, behind: true));
        canvas.Children.Add(front);
        return front;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_behind) DrawFloors(dc);
        else DrawFront(dc);
    }

    private void DrawFloors(DrawingContext dc)
    {
        var pen = Pen(FloorBrush, 0.8);
        foreach (var floor in _diagram.Floors)
        {
            dc.DrawLine(pen, new Point(floor.Left, floor.Y), new Point(floor.Right, floor.Y));
            var name = Text(floor.Name, RiserDiagram.FloorTextHeight);
            DrawText(dc, name, floor.Left + name.Width / 2, floor.Y + RiserDiagram.FloorTextHeight * 0.7);
        }
    }

    private void DrawFront(DrawingContext dc)
    {
        const double half = RiserDiagram.GapLength / 2;
        foreach (var crossing in _diagram.Crossings)
        {
            double x = crossing.At.X, y = crossing.At.Y;
            var wide = crossing.Under.Attr.LineWidth + 2;
            dc.DrawRectangle(Brushes.White, null, new Rect(x - wide / 2, y - half, wide, 2 * half));

            var color = crossing.Over.Attr.Color;
            var pen = Pen(Frozen(Color.FromArgb(color.A, color.R, color.G, color.B)), crossing.Over.Attr.LineWidth);
            dc.DrawLine(pen, new Point(x - wide / 2 - 0.5, y), new Point(x + wide / 2 + 0.5, y));
        }

        foreach (var text in _diagram.Texts)
            DrawText(dc, Text(text.Text, RiserDiagram.SizeTextHeight), text.Center.X, text.Center.Y);
    }

    private static void DrawText(DrawingContext dc, FormattedText text, double x, double y)
    {
        dc.PushTransform(new ScaleTransform(1, -1, x, y));
        dc.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
        dc.Pop();
    }

    private static FormattedText Text(string text, double height) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Arial"), height, TextBrush, 1);

    private static readonly Brush FloorBrush = Frozen((Color)ColorConverter.ConvertFromString(RiserSvg.FloorColor));
    private static readonly Brush TextBrush = Frozen((Color)ColorConverter.ConvertFromString(RiserSvg.TextColor));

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
