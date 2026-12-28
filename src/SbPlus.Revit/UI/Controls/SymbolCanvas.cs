using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
public sealed class SymbolCanvas : SymbolPreview
{
    private const double GrabDistance = 10;
    private const double SnapDistance = 8;
    private const double DragStart = 3;

    private static readonly Color PortColor = new(232, 89, 12);
    private static readonly Color PortTextColor = new(163, 60, 0);
    private static readonly Color MarkColor = new(0, 95, 184);
    private static readonly Color LineColor = new(90, 90, 90);

    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(SymbolEditorViewModel), typeof(SymbolCanvas), new PropertyMetadata(null, OnEditorChanged));

    private readonly Overlay _overlay;
    private readonly List<(Rect Place, int Connector)> _connectors = [];
    private int _dragged = -1;
    private Point _pressed;
    /// <summary>Where the dragged port, or the one about to be added, would land.</summary>
    private (double X, double Y, Side Side)? _landing;

    public SymbolCanvas()
    {
        Focusable = true;
        _overlay = new Overlay(DrawOverlay);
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
        if (_dragged >= 0) ReleaseMouseCapture(); // the symbol changed under the drag
        base.Redraw();
        if (Drawing?.Images.Any(i => i is not null) == true) Background = Checkers(Palette.IsDark);
        Children.Add(_overlay);
        _overlay.InvalidateVisual();
    }

    /// <summary>Here the whole canvas becomes paper; a sheet would hide what is transparent.</summary>
    protected override void ShowPaper(Canvas symbol, Rect place) => Background = GlyphDrawing.ToBrush(Palette.Background);

    private static void OnEditorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (SymbolCanvas)d;
        if (e.OldValue is SymbolEditorViewModel old) old.PropertyChanged -= canvas.OnEditorPropertyChanged;
        if (e.NewValue is SymbolEditorViewModel editor) editor.PropertyChanged += canvas.OnEditorPropertyChanged;
        canvas._overlay.InvalidateVisual();
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Cursor = !IsLinking && Editor!.Tool != EditTool.Select ? Cursors.Cross : null;
        if (_dragged < 0) _landing = null;
        _overlay.InvalidateVisual();
    }

    // --- Mouse and keyboard

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Before anything else: this also ends typing in a field, which can still change the symbol.
        Focus();
        if (Editor is not { } editor || Drawing is null) return;
        e.Handled = true;

        var at = e.GetPosition(this);
        var (x, y) = ToSymbol(at);
        var port = PortAt(at);
        if (IsLinking)
        {
            // Ports first: the line of one port can run over another.
            var label = _connectors.FindLastIndex(c => c.Place.Contains(at));
            if (port >= 0) editor.ClickPortToLink(port);
            else if (label >= 0) editor.SelectedConnector = _connectors[label].Connector;
        }
        else if (editor.Tool == EditTool.PickColor)
        {
            editor.PickColorAt(x, y);
        }
        else if (port >= 0)
        {
            editor.SelectedPort = port;
            _pressed = at;
            if (CaptureMouse()) _dragged = port;
        }
        else if (editor.Tool == EditTool.Port)
        {
            editor.AddPort(x, y, SnapDistance / Scale);
        }
        else
        {
            editor.SelectedPort = -1;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Editor is not { } editor || Drawing is null || IsLinking) return;

        var at = e.GetPosition(this);
        var landing = _landing;
        if (_dragged >= 0)
        {
            if (landing is not null || (at - _pressed).Length > DragStart) landing = Snap(editor, at);
        }
        else
        {
            landing = editor.Tool == EditTool.Port && PortAt(at) < 0 ? Snap(editor, at) : null;
        }

        if (landing == _landing) return;
        _landing = landing;
        _overlay.InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragged < 0) return;
        var (port, landing) = (_dragged, _landing);
        ReleaseMouseCapture(); // forgets the drag
        if (landing is { } to) Editor?.MovePort(port, to.X, to.Y);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragged = -1;
        _landing = null;
        _overlay.InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragged >= 0 || _landing is null) return;
        _landing = null;
        _overlay.InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsLinking) return;
        if (e.Key == Key.Escape && _dragged >= 0)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && _dragged < 0 && Editor is { SelectedPort: >= 0 } editor)
        {
            editor.RemovePortCommand.Execute(null);
            e.Handled = true;
        }
    }

    private (double X, double Y, Side Side) Snap(SymbolEditorViewModel editor, Point at)
    {
        var (x, y) = ToSymbol(at);
        return editor.Snap(x, y, SnapDistance / Scale);
    }

    private (double X, double Y) ToSymbol(Point p) => ((p.X - ActualWidth / 2) / Scale, (p.Y - ActualHeight / 2) / Scale);

    private Point ToScreen(double x, double y) => new(ActualWidth / 2 + x * Scale, ActualHeight / 2 + y * Scale);

    private int PortAt(Point at)
    {
        var (nearest, distance) = (-1, GrabDistance);
        for (var i = 0; i < Ports.Count; i++)
        {
            var d = (ToScreen(Ports[i].X, Ports[i].Y) - at).Length;
            if (d <= distance) (nearest, distance) = (i, d);
        }

        return nearest;
    }

    // --- Drawing

    private void DrawOverlay(DrawingContext dc)
    {
        _connectors.Clear();
        if (Editor is not { } editor || Drawing is null) return;
        if (IsLinking) DrawLinks(dc, editor);
        else if (editor.Tool != EditTool.PickColor) DrawPorts(dc, editor);
    }

    private void DrawPorts(DrawingContext dc, SymbolEditorViewModel editor)
    {
        for (var i = 0; i < Ports.Count; i++)
        {
            var port = Ports[i];
            if (i == _dragged && _landing is { } landing) port = port with { X = landing.X, Y = landing.Y };
            var selected = i == editor.SelectedPort;
            DrawPort(dc, port, port.Name, PortColor, 1.5, isArrow: true, selected);
        }

        if (_dragged < 0 && _landing is { } next)
        {
            var center = ToScreen(next.X, next.Y);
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

    /// <summary>Draws a port, its line out of the symbol when it has a color, and its text; returns the place of the last two.</summary>
    private Rect DrawPort(DrawingContext dc, GlyphPort port, string? name, Color? lineColor, double thickness, bool isArrow, bool selected)
    {
        var center = ToScreen(port.X, port.Y);
        var (ox, oy) = port.Side switch { Side.Right => (1, 0), Side.Bottom => (0, 1), Side.Left => (-1, 0), _ => (0, -1) };
        var outward = new Vector(ox, oy);
        var glyph = Drawing!.Glyph;
        var toEdge = ox != 0 ? glyph.Width / 2 - ox * port.X : glyph.Height / 2 - oy * port.Y;
        var end = center + outward * (Math.Max(0, toEdge * Scale) + (lineColor is null ? 8 : 28));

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

        var line = new Rect(center + outward * GrabDistance, end);
        line.Inflate(Math.Abs(oy) * 6, Math.Abs(ox) * 6);
        place.Union(line);
        return place;
    }

    private FormattedText Text(string text, Color color) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        TextElement.GetFontSize(this), GlyphDrawing.ToBrush(Palette.MapText(color)), VisualTreeHelper.GetDpi(this).PixelsPerDip);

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
