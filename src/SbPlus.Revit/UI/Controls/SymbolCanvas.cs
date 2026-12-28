using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using SbPlus.Core.Symbols;
using Color = Microsoft.Msagl.Drawing.Color;
using FormattedText = System.Windows.Media.FormattedText;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using TextElement = System.Windows.Documents.TextElement;

namespace SbPlus.Revit.UI.Controls;

/// <summary>
/// The symbol with its edge ports, to edit them or, with <see cref="IsLinking"/>, to link the connectors
/// of a family to them. Turns the mouse into calls to the view model and draws what that holds.
/// </summary>
/// <remarks>
/// Three systems of coordinates: the screen (this canvas), the drawing, which stays put while the user draws, and the
/// symbol, whose zero is the centre of its box and so moves when the drawing grows. Edge ports are in the last one.
/// </remarks>
public sealed partial class SymbolCanvas : SymbolPreview
{
    private const double GrabDistance = 10;
    private const double SnapDistance = 8;

    private static readonly Color PortColor = new(232, 89, 12);
    private static readonly Color PortTextColor = new(163, 60, 0);
    private static readonly Color MarkColor = new(0, 95, 184);
    private static readonly Color LineColor = new(90, 90, 90);

    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(SymbolEditorViewModel), typeof(SymbolCanvas), new PropertyMetadata(null, OnEditorChanged));

    private readonly Overlay _overlay, _under;
    private readonly List<(Rect Place, int Connector)> _connectors = [];
    /// <summary>Where the names of the ports were drawn, by port.</summary>
    private readonly List<Rect> _portLabels = [];

    /// <summary>Where the dragged port, or the one about to be added, would land.</summary>
    private (double X, double Y, Side Side)? _landing;

    public SymbolCanvas()
    {
        Focusable = true;
        InputMethod.SetIsInputMethodEnabled(this, false); // letters are shortcuts here
        _under = new Overlay(DrawUnder);
        _overlay = new Overlay(DrawOverlay);
        Children.Insert(0, _under);
        Children.Add(_overlay);
        AddField();
    }

    public SymbolEditorViewModel? Editor
    {
        get => (SymbolEditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    /// <summary>Whether a click links connectors, rather than editing ports.</summary>
    public bool IsLinking { get; set; }

    protected override Size Room => new(110, 64);

    private IReadOnlyList<GlyphPort> Ports => Drawing?.Glyph.Ports ?? [];

    protected override void Redraw()
    {
        if (_drag is Drag.Port or Drag.Turn) ReleaseMouseCapture(); // the symbol changed under the drag
        base.Redraw();
        if (Drawing?.Images.Any(i => i is not null) == true) Background = Checkers(Palette.IsDark);
        _under.InvalidateVisual();
        _overlay.InvalidateVisual();
    }

    /// <summary>Here the whole canvas becomes paper; a sheet would hide what is transparent.</summary>
    protected override void ShowPaper(Canvas symbol, Rect place) => Background = GlyphDrawing.ToBrush(Palette.Background);

    private static void OnEditorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (SymbolCanvas)d;
        if (e.OldValue is SymbolEditorViewModel old)
        {
            old.PropertyChanged -= canvas.OnEditorPropertyChanged;
            old.ViewReset -= canvas.ResetView;
            old.Stepped -= canvas.OnStepped;
        }

        if (e.NewValue is SymbolEditorViewModel editor)
        {
            editor.PropertyChanged += canvas.OnEditorPropertyChanged;
            editor.ViewReset += canvas.ResetView;
            editor.Stepped += canvas.OnStepped;
        }

        canvas._overlay.InvalidateVisual();
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SymbolEditorViewModel.ViewScale)) return;
        if (!IsLinking) FollowTool(Editor!.Tool);
        if (_drag != Drag.Port) _landing = null;
        _overlay.InvalidateVisual();
    }

    // --- Drawing

    private void DrawOverlay(DrawingContext dc)
    {
        _connectors.Clear();
        if (Editor is not { } editor || Drawing is null) return;
        if (IsLinking)
        {
            DrawLinks(dc, editor);
            return;
        }

        if (editor.Tool != EditTool.PickColor)
        {
            DrawSelection(dc, editor);
            DrawPorts(dc, editor);
            DrawDimensions(dc, editor);
            DrawBegun(dc, editor);
        }

        DrawRulers(dc, editor);
    }

    private void DrawPorts(DrawingContext dc, SymbolEditorViewModel editor)
    {
        _portLabels.Clear();
        for (var i = 0; i < Ports.Count; i++)
        {
            var port = Ports[i];
            if (i == _draggedPort && _drag == Drag.Port && _landing is { } landing) port = port with { X = landing.X, Y = landing.Y };
            if (i == _draggedPort && _drag == Drag.Turn && _turned is { } side) port = port with { Side = side };
            var selected = i == editor.SelectedPort;
            _portLabels.Add(DrawPort(dc, port, port.Name, PortColor, selected ? 2.5 : 1.5, isArrow: true, selected));
            if (selected) DrawGrip(dc, LineOf(port).Tip);
        }

        if (_drag != Drag.Port && _landing is { } next)
        {
            var center = SymbolToScreen(next.X, next.Y);
            dc.DrawEllipse(null, new Pen(GlyphDrawing.ToBrush(Palette.MapLine(PortColor)), 1.5), center, 6, 6);
        }
    }

    private void DrawLinks(DrawingContext dc, SymbolEditorViewModel editor)
    {
        for (var i = 0; i < Ports.Count; i++)
        {
            var port = Ports[i];
            var connector = editor.ConnectorOf(port.Name);
            var selected = connector >= 0 && connector == editor.SelectedConnector;
            if (connector < 0)
            {
                DrawPort(dc, port, port.Name, null, 0, isArrow: false, selected: false);
                continue;
            }

            var label = DrawPort(dc, port, $"{editor.Connectors[connector].Number} \u00B7 {port.Name}",
                selected ? MarkColor : LineColor, selected ? 4 : 2, isArrow: false, selected);
            label.Union(LineRect(port));
            _connectors.Add((label, connector));
        }

        // Connectors without a port wait at the bottom.
        double x = 10, y = ActualHeight - 30;
        for (var i = 0; i < editor.Connectors.Count; i++)
        {
            var connector = editor.Connectors[i];
            if (connector.IsLinked) continue;
            var selected = i == editor.SelectedConnector;
            var text = Text(connector.Label, PortTextColor);
            if (x > 10 && x + text.Width + 12 > ActualWidth) (x, y) = (10, y - 26);
            var place = new Rect(x, y, text.Width + 12, 22);
            var pen = new Pen(GlyphDrawing.ToBrush(Palette.MapLine(selected ? MarkColor : PortColor)), selected ? 2.5 : 1);
            dc.DrawRoundedRectangle(GlyphDrawing.ToBrush(Palette.Background), pen, place, 3, 3);
            dc.DrawText(text, new Point(x + 6, y + (22 - text.Height) / 2));
            _connectors.Add((place, i));
            x += place.Width + 6;
        }
    }

    /// <summary>Where a port is on the screen and where the end of its line is.</summary>
    private (Point Center, Vector Outward, Point Tip) LineOf(GlyphPort port, double beyond = 28)
    {
        var (ox, oy) = port.Side switch { Side.Right => (1, 0), Side.Bottom => (0, 1), Side.Left => (-1, 0), _ => (0, -1) };
        var glyph = Drawing!.Glyph;
        var toEdge = ox != 0 ? glyph.Width / 2 - ox * port.X : glyph.Height / 2 - oy * port.Y;
        var center = SymbolToScreen(port.X, port.Y);
        var outward = new Vector(ox, oy);
        return (center, outward, center + outward * (Math.Max(0, toEdge * Scale) + beyond));
    }

    /// <summary>The place on the screen that belongs to the line of a port, without its dot.</summary>
    private Rect LineRect(GlyphPort port)
    {
        var (center, outward, tip) = LineOf(port);
        var line = new Rect(center + outward * GrabDistance, tip);
        line.Inflate(Math.Abs(outward.Y) * 6, Math.Abs(outward.X) * 6);
        return line;
    }

    /// <summary>The port whose dot, or else whose arrow or name, is at a point of the screen, or -1.</summary>
    private int PortAt(Point at, bool dotsOnly = false)
    {
        var (nearest, distance) = (-1, GrabDistance);
        for (var i = 0; i < Ports.Count; i++)
        {
            var d = (SymbolToScreen(Ports[i].X, Ports[i].Y) - at).Length;
            if (d <= distance) (nearest, distance) = (i, d);
        }

        for (var i = Ports.Count - 1; i >= 0 && nearest < 0 && !dotsOnly; i--)
        {
            if (LineRect(Ports[i]).Contains(at) || (i < _portLabels.Count && _portLabels[i].Contains(at))) nearest = i;
        }

        return nearest;
    }

    private (double X, double Y) ToSymbol(Point p) => ((p.X - Center.X) / Scale, (p.Y - Center.Y) / Scale);

    private Point SymbolToScreen(double x, double y) => new(Center.X + x * Scale, Center.Y + y * Scale);

    /// <summary>Draws a port, its line out of the symbol when it has a color, and its name; returns the place of the name.</summary>
    private Rect DrawPort(DrawingContext dc, GlyphPort port, string? name, Color? lineColor, double thickness, bool isArrow, bool selected)
    {
        var (center, outward, end) = LineOf(port, lineColor is null ? 8 : 28);
        var (ox, oy) = (outward.X, outward.Y);
        if (lineColor is { } color)
        {
            var pen = new Pen(GlyphDrawing.ToBrush(Palette.MapLine(color)), thickness);
            dc.DrawLine(pen, center, end);
            if (isArrow)
            {
                var across = new Vector(-oy, ox);
                dc.DrawLine(pen, end, end - outward * 7 + across * 4);
                dc.DrawLine(pen, end, end - outward * 7 - across * 4);
            }
        }

        var dot = GlyphDrawing.ToBrush(Palette.MapLine(PortColor));
        var ring = selected ? new Pen(GlyphDrawing.ToBrush(Palette.MapLine(MarkColor)), 3) : new Pen(GlyphDrawing.ToBrush(Palette.Background), 1.5);
        dc.DrawEllipse(dot, ring, center, selected ? 8 : 6, selected ? 8 : 6);

        var text = Text(name ?? "", PortTextColor);
        // Beyond the end of the line: beside it on the left and right, above or below it on the others.
        var middle = end + new Vector(ox * (text.Width / 2 + 5), oy * (text.Height / 2 + 3));
        var place = new Rect(middle.X - text.Width / 2, middle.Y - text.Height / 2, text.Width, text.Height);
        dc.DrawText(text, place.TopLeft);

        return place;
    }

    private FormattedText Text(string text, Color color) => Text(text, GlyphDrawing.ToBrush(Palette.MapText(color)));

    private FormattedText Text(string text, Brush brush, double smaller = 0) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextElement.GetFontSize(this) - smaller, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>The usual pattern for what is transparent.</summary>
    private static Brush Checkers(bool isDark)
    {
        var (back, squares) = isDark ? (new Color(30, 30, 30), new Color(52, 52, 52)) : (Color.White, new Color(226, 226, 226));
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(GlyphDrawing.ToBrush(back), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        tile.Children.Add(new GeometryDrawing(GlyphDrawing.ToBrush(squares), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        tile.Children.Add(new GeometryDrawing(GlyphDrawing.ToBrush(squares), null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        var brush = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private sealed class Overlay : FrameworkElement
    {
        private readonly Action<DrawingContext> _draw;

        public Overlay(Action<DrawingContext> draw)
        {
            _draw = draw;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) => _draw(dc);
    }
}
