using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SbPlus.Core.Symbols.Editing;
using Brush = System.Windows.Media.Brush;
using Color = Microsoft.Msagl.Drawing.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace SbPlus.Revit.UI.Controls;

/// <summary>What part of the drawing shows: zoom, pan, the grid and the rulers. The link canvas always shows all of it.</summary>
public sealed partial class SymbolCanvas
{
    private const double RulerSize = 20;
    private const double MinZoom = 0.2, MaxZoom = 80;

    /// <summary>Screen units per unit of the drawing.</summary>
    private double _zoom = 1;
    /// <summary>Where zero of the drawing is on the screen.</summary>
    private Point _zero;
    private bool _needsFit = true;
    /// <summary>Whether the view is as <see cref="Fit"/> left it, so that it can follow the size of the window.</summary>
    private bool _isFitted;
    /// <summary>The symbol it was fitted to.</summary>
    private (double Width, double Height, SketchPoint Origin) _fittedTo;

    private SketchPoint ToDrawing(Point p) => new((p.X - _zero.X) / _zoom, (p.Y - _zero.Y) / _zoom);

    private Point ToScreen(SketchPoint p) => new(_zero.X + p.X * _zoom, _zero.Y + p.Y * _zoom);

    protected override (double Scale, Point Center) PlaceSymbol(SymbolDrawing drawing)
    {
        if (IsLinking) return base.PlaceSymbol(drawing);
        if (_needsFit)
        {
            const double sides = 104, ends = 72; // for the names of ports and the dimensions
            _zoom = Math.Min((ActualWidth - RulerSize - 2 * sides) / drawing.Glyph.Width, (ActualHeight - RulerSize - 2 * ends) / drawing.Glyph.Height);
            _zoom = Math.Min(MaxZoom, Math.Max(MinZoom, _zoom));
            _zero = new Point((ActualWidth + RulerSize) / 2 - drawing.Origin.X * _zoom, (ActualHeight + RulerSize) / 2 - drawing.Origin.Y * _zoom);
            _needsFit = false;
            _isFitted = true;
            _fittedTo = (drawing.Glyph.Width, drawing.Glyph.Height, drawing.Origin);
            if (Editor is { } editor) editor.ViewScale = _zoom;
        }

        return (_zoom, ToScreen(drawing.Origin));
    }

    /// <summary>Shows the whole symbol, as large as fits.</summary>
    public void Fit()
    {
        _needsFit = true;
        Redraw();
    }

    private void ResetView()
    {
        ForgetBegun();
        Fit();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        // A message that comes or goes changes the size as well, and must not move the drawing under the mouse.
        if (_isFitted && _drag == Drag.None && _points.Count == 0 && Drawing is { } drawing
            && _fittedTo == (drawing.Glyph.Width, drawing.Glyph.Height, drawing.Origin)) _needsFit = true;
        base.OnRenderSizeChanged(sizeInfo);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsLinking || Drawing is null) return;
        var at = e.GetPosition(this);
        var under = ToDrawing(at);
        _zoom = Math.Min(MaxZoom, Math.Max(MinZoom, _zoom * Math.Pow(1.2, e.Delta / 120.0)));
        _zero = new Point(at.X - under.X * _zoom, at.Y - under.Y * _zoom);
        ShowView();
        e.Handled = true;
    }

    private void PanTo(Point at)
    {
        _zero += at - _pressed;
        _pressed = at;
        ShowView();
    }

    private void ShowView()
    {
        _isFitted = false;
        Redraw();
        if (Editor is { } editor) editor.ViewScale = _zoom;
    }

    // --- Grid

    private void DrawUnder(DrawingContext dc)
    {
        if (IsLinking || Drawing is null || Editor is not { } editor) return;
        double[] times = editor.IsMetric ? [1, 5, 10, 50, 100] : [1, 2, 4, 8, 16, 32, 64];
        var step = times.Select(t => t * editor.GridStep * _zoom).FirstOrDefault(s => s >= 9);
        if (step <= 0) return;

        var dot = GlyphDrawing.ToBrush(Palette.IsDark ? new Color(92, 92, 92) : new Color(190, 190, 190));
        var brush = new DrawingBrush(new GeometryDrawing(dot, null, new RectangleGeometry(new Rect(step / 2 - 0.6, step / 2 - 0.6, 1.2, 1.2))))
        {
            TileMode = TileMode.Tile,
            Viewbox = new Rect(0, 0, step, step),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(_zero.X % step - step / 2, _zero.Y % step - step / 2, step, step),
            ViewportUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    // --- Rulers, in paper units from the top left corner of the symbol

    private void DrawRulers(DrawingContext dc, SymbolEditorViewModel editor)
    {
        var back = Theme("SbToolbarBackground");
        var line = new Pen(Theme("SbSecondaryText"), 1);
        dc.DrawRectangle(back, null, new Rect(0, 0, ActualWidth, RulerSize));
        dc.DrawRectangle(back, null, new Rect(0, 0, RulerSize, ActualHeight));

        var unit = editor.IsMetric ? PaperLength.UnitsPerInch / 25.4 : PaperLength.UnitsPerInch;
        double[] steps = editor.IsMetric ? [1, 5, 10, 50, 100, 500] : [1 / 32.0, 1 / 16.0, 1 / 8.0, 1 / 4.0, 1 / 2.0, 1, 2, 4, 8, 16];
        double[] labels = editor.IsMetric ? [1, 5, 10, 50, 100, 500] : steps;
        var tick = First(steps, 6);
        var label = First(labels, 52);
        var corner = SymbolToScreen(-Drawing!.Glyph.Width / 2, -Drawing.Glyph.Height / 2);

        DrawTicks(corner.X, ActualWidth, isTop: true);
        DrawTicks(corner.Y, ActualHeight, isTop: false);
        dc.DrawRectangle(back, null, new Rect(0, 0, RulerSize, RulerSize));
        var edge = new Pen(Theme("SbBorderBrush"), 1);
        dc.DrawLine(edge, new Point(RulerSize, RulerSize), new Point(ActualWidth, RulerSize));
        dc.DrawLine(edge, new Point(RulerSize, RulerSize), new Point(RulerSize, ActualHeight));
        if (_cursor is { } cursor)
        {
            var mark = new Pen(Theme("SbAccent"), 1.5);
            if (cursor.X > RulerSize) dc.DrawLine(mark, new Point(cursor.X, 0), new Point(cursor.X, RulerSize));
            if (cursor.Y > RulerSize) dc.DrawLine(mark, new Point(0, cursor.Y), new Point(RulerSize, cursor.Y));
        }

        double First(double[] from, double least)
        {
            foreach (var s in from)
                if (s * unit * _zoom >= least) return s;
            return from[from.Length - 1];
        }

        void DrawTicks(double zero, double length, bool isTop)
        {
            var spacing = tick * unit * _zoom;
            var every = (int)Math.Round(label / tick);
            for (var i = (int)Math.Ceiling((RulerSize - zero) / spacing); zero + i * spacing < length; i++)
            {
                var at = Math.Round(zero + i * spacing) + 0.5; // sharp on the usual screen
                var size = i % every == 0 ? 12 : i * 2 % every == 0 ? 7 : 4;
                dc.DrawLine(line, isTop ? new Point(at, RulerSize - size) : new Point(RulerSize - size, at),
                    isTop ? new Point(at, RulerSize) : new Point(RulerSize, at));
                if (i % every != 0) continue;

                var value = i == 0 ? "0" : (i < 0 ? "-" : "") + editor.LengthText(Math.Abs(i) * tick * unit);
                var text = Text(value, line.Brush, smaller: 2);
                if (isTop)
                {
                    dc.DrawText(text, new Point(at + 3, -1));
                }
                else
                {
                    dc.PushTransform(new RotateTransform(-90, 0, at));
                    dc.DrawText(text, new Point(3, at - 1));
                    dc.Pop();
                }
            }
        }
    }

    /// <summary>A color of the theme, for what lies on the drawing but is not part of it.</summary>
    private Brush Theme(string key) => (Brush)FindResource(key);
}
