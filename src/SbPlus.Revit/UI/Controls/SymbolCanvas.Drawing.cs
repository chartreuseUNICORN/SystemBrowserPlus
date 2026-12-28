using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Color = Microsoft.Msagl.Drawing.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace SbPlus.Revit.UI.Controls;

/// <summary>The mouse and the keyboard, and what shows of a shape that is begun or selected.</summary>
public sealed partial class SymbolCanvas
{
    private const double DragStart = 3;
    private static readonly Color SnapColor = new(0, 128, 72);

    private enum Drag { None, Port, Turn, Shapes, Grip, Window, Pan }

    private Drag _drag;
    /// <summary>Whether the mouse went far enough for a drag, rather than a click.</summary>
    private bool _hasMoved;
    private Point _pressed;
    private Point? _cursor;

    private int _draggedPort = -1;
    private Side? _turned;

    private SketchGrip _grip;
    /// <summary>The point that is held, and how far beside it the mouse was pressed.</summary>
    private SketchPoint _held;
    private Vector _besideHeld;
    private SketchPoint? _gripFrom;
    private IReadOnlyList<int> _moving = [];
    private int _clicked;

    private EditTool _tool;
    /// <summary>The points of what is being drawn; for lines all that were joined so far.</summary>
    private readonly List<SketchPoint> _points = [];
    private bool _pressBegan;
    private SnapPoint? _snap;

    /// <summary>Raised when the user wants to type in the selected text.</summary>
    public event Action? TextEditRequested;

    private double Reach => SnapDistance / _zoom;

    /// <summary>Whether a length can be typed for the next point.</summary>
    private bool CanTypePoint => _points.Count > 0 && Editor?.Tool is EditTool.Line or EditTool.Circle
        || _points.Count == 1 && Editor?.Tool == EditTool.Arc;

    // --- Following the view model

    private void FollowTool(EditTool tool)
    {
        if (tool == _tool) return;
        _tool = tool;
        ForgetBegun();
        ShowCursor();
        // So that keys reach the drawing after a click on the tool.
        if (tool != EditTool.Select && IsVisible) Focus();
    }

    /// <summary>Drops a shape that is not finished.</summary>
    private void ForgetBegun()
    {
        _points.Clear();
        _snap = null;
        CloseField();
        _overlay.InvalidateVisual();
    }

    private void OnStepped(bool isUndo)
    {
        if (_points.Count == 0) return;
        // Undo takes the last line away, and the next one starts where that did.
        if (isUndo && _tool == EditTool.Line && _points.Count > 1) _points.RemoveAt(_points.Count - 1);
        else ForgetBegun();
        CloseField();
        _overlay.InvalidateVisual();
    }

    private void ShowCursor()
    {
        if (IsLinking) return;
        Cursor = _drag == Drag.Pan ? Cursors.ScrollAll
            : _tool != EditTool.Select ? Cursors.Cross
            : _cursor is not { } at ? null
            : ValueAt(at) is not null ? Cursors.Hand
            : TipAt(at) || GripAt(at) is not null ? Cursors.SizeAll
            : null;
    }

    // --- Mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (IsLinking || Drawing is null || e.Handled) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            if (e.ClickCount == 2) Fit();
            else if (_drag == Drag.None) Begin(Drag.Pan, e.GetPosition(this));
            ShowCursor();
        }
        else if (e.ChangedButton == MouseButton.Right && _points.Count > 0)
        {
            ForgetBegun();
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || _drag != Drag.Pan) return;
        ReleaseMouseCapture();
        ShowCursor();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Before anything else: this also ends typing in a field, which can still change the symbol.
        Focus();
        if (Editor is not { } editor || Drawing is null) return;
        e.Handled = true;
        if (_drag != Drag.None) return;

        var at = e.GetPosition(this);
        if (IsLinking)
        {
            // Ports first: the line of one port can run over another.
            var port = PortAt(at, dotsOnly: true);
            var label = _connectors.FindLastIndex(c => c.Place.Contains(at));
            if (port >= 0) editor.ClickPortToLink(port);
            else if (label >= 0) editor.SelectedConnector = _connectors[label].Connector;
            return;
        }

        if (at.X < RulerSize || at.Y < RulerSize) return;
        _cursor = at;
        switch (editor.Tool)
        {
            case EditTool.Select:
                PressToSelect(editor, at, e.ClickCount);
                break;
            case EditTool.PickColor:
                var (x, y) = ToSymbol(at);
                editor.PickColorAt(x, y);
                break;
            case EditTool.Fill:
                editor.FillAt(ToDrawing(at));
                break;
            case EditTool.Port when PortAt(at) is >= 0 and var there:
                PressPort(editor, there, at);
                break;
            case EditTool.Port:
                var (px, py) = ToSymbol(at);
                editor.AddPort(px, py, Reach);
                break;
            case var _ when e.ClickCount > 1: // the first click placed the point
                if (editor.Tool == EditTool.Line) ForgetBegun();
                break;
            default:
                FindTarget(editor, at);
                _pressed = at;
                _pressBegan = _points.Count == 0;
                if (Target(out var why) is { } target) Place(editor, target);
                else if (why is not null) editor.Tell(why);
                break;
        }
    }

    private void PressToSelect(SymbolEditorViewModel editor, Point at, int clicks)
    {
        var value = _values.FindLastIndex(v => v.Place.Contains(at));
        if (value >= 0)
        {
            OpenDimension(_values[value].Place, _values[value].Dimension);
            return;
        }

        var point = ToDrawing(at);
        var isAdding = (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;
        var shape = editor.ShapeAt(point, Reach);
        if (clicks == 2 && shape is { } text && editor.Shape(text) is SketchText)
        {
            editor.Select([text]);
            TextEditRequested?.Invoke();
        }
        else if (TipAt(at))
        {
            _draggedPort = editor.SelectedPort;
            Begin(Drag.Turn, at);
        }
        else if (!isAdding && GripAt(at) is { } grip)
        {
            _grip = grip;
            Begin(Drag.Grip, at);
        }
        else if (PortAt(at) is >= 0 and var port)
        {
            PressPort(editor, port, at);
        }
        else if (shape is { } id)
        {
            if (isAdding)
            {
                editor.Toggle(id);
                return;
            }

            if (!editor.SelectedShapes.Contains(id)) editor.Select([id]);
            _clicked = id;
            Begin(Drag.Shapes, at);
        }
        else
        {
            if (!isAdding)
            {
                editor.Select([]);
                editor.SelectedPort = -1;
            }

            Begin(Drag.Window, at);
        }
    }

    private void PressPort(SymbolEditorViewModel editor, int port, Point at)
    {
        editor.SelectedPort = port;
        _draggedPort = port;
        Begin(Drag.Port, at);
    }

    private void Begin(Drag drag, Point at)
    {
        _pressed = at;
        _hasMoved = false;
        _turned = null;
        if (CaptureMouse()) _drag = drag;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Editor is not { } editor || Drawing is null || IsLinking) return;

        var at = e.GetPosition(this);
        _cursor = at;
        if (_drag == Drag.Pan)
        {
            PanTo(at);
            return;
        }

        if (_drag == Drag.None)
        {
            if (editor.Tool == EditTool.Port) _landing = PortAt(at) < 0 ? SnapPort(editor, at) : null;
            else if (editor.Tool is EditTool.Line or EditTool.Arc or EditTool.Circle or EditTool.Text) FindTarget(editor, at);
            ShowCursor();
            _overlay.InvalidateVisual();
            return;
        }

        if (!_hasMoved)
        {
            if ((at - _pressed).Length <= DragStart) return;
            if (_drag is Drag.Shapes or Drag.Grip && !BeginMove(editor))
            {
                ReleaseMouseCapture();
                return;
            }

            _hasMoved = true;
        }

        switch (_drag)
        {
            case Drag.Port:
                _landing = SnapPort(editor, at);
                break;
            case Drag.Turn when _draggedPort < Ports.Count:
                var port = Ports[_draggedPort];
                var way = at - SymbolToScreen(port.X, port.Y);
                if (way.Length > GrabDistance)
                {
                    _turned = Math.Abs(way.X) >= Math.Abs(way.Y)
                        ? way.X < 0 ? Side.Left : Side.Right
                        : way.Y < 0 ? Side.Top : Side.Bottom;
                }

                break;
            case Drag.Shapes:
                var moved = editor.SnapMove(_held, ToDrawing(at - _besideHeld), Reach, _moving);
                _snap = moved;
                editor.DragShapes(moved.At.X - _held.X, moved.At.Y - _held.Y);
                break;
            case Drag.Grip:
                var to = ToDrawing(at - _besideHeld);
                // What moves a whole shape keeps it on the grid; an end or the size of a circle goes to a grid point itself.
                var isWhole = _grip.Kind == GripKind.Center || (_grip.Kind == GripKind.Middle && editor.Shape(_grip.Shape) is SketchLine);
                var snap = isWhole ? editor.SnapMove(_held, to, Reach, _moving) : editor.SnapTo(to, Reach, _gripFrom, _moving);
                _snap = snap;
                editor.DragGrip(_grip, snap.At);
                break;
        }

        _overlay.InvalidateVisual();
    }

    private bool BeginMove(SymbolEditorViewModel editor)
    {
        var pressed = ToDrawing(_pressed);
        var isGrip = _drag == Drag.Grip;
        IReadOnlyList<int> shapes = isGrip ? [_grip.Shape] : editor.SelectedShapes;
        _held = isGrip ? _grip.At : editor.HeldPoint(pressed, Reach, shapes);
        _besideHeld = _pressed - ToScreen(_held);
        _moving = editor.MovingWith(shapes, isGrip ? _grip : null);
        _gripFrom = isGrip && editor.Shape(_grip.Shape) is SketchLine line
            ? _grip.Kind == GripKind.Start ? line.End : _grip.Kind == GripKind.End ? line.Start : null
            : null;
        return editor.BeginDrag();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Editor is not { } editor) return;
        if (_drag is Drag.None or Drag.Pan)
        {
            // A line or circle can be dragged too, in place of two clicks.
            if (!_pressBegan || _points.Count != 1 || editor.Tool is not (EditTool.Line or EditTool.Circle)) return;
            _pressBegan = false;
            var up = e.GetPosition(this);
            if ((up - _pressed).Length < 10) return;
            FindTarget(editor, up);
            if (Target(out _) is { } target) Place(editor, target);
            ForgetBegun();
            e.Handled = true;
            return;
        }

        var (drag, landing, turned) = (_drag, _landing, _turned);
        _drag = Drag.None; // so that letting go of the mouse does not cancel it
        ReleaseMouseCapture();
        _landing = null;
        _snap = null;
        switch (drag)
        {
            case Drag.Port when landing is { } to:
                editor.MovePort(_draggedPort, to.X, to.Y);
                break;
            case Drag.Turn when turned is { } side:
                editor.TurnPort(_draggedPort, side);
                break;
            case Drag.Shapes or Drag.Grip when _hasMoved:
                editor.EndDrag(keep: true);
                break;
            case Drag.Shapes when editor.SelectedShapes.Count > 1:
                editor.Select([_clicked]);
                break;
            case Drag.Window when _hasMoved:
                var at = e.GetPosition(this);
                var found = editor.ShapesIn(ToDrawing(_pressed), ToDrawing(at), touching: at.X < _pressed.X);
                editor.AddToSelection(found);
                break;
        }

        _draggedPort = -1;
        ShowCursor();
        _overlay.InvalidateVisual();
        e.Handled = true;
    }

    /// <summary>The mouse was taken away, or Esc pressed: puts everything back.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource != this || _drag == Drag.None) return;
        var drag = _drag;
        _drag = Drag.None;
        _draggedPort = -1;
        _landing = null;
        _snap = null;
        if (drag is Drag.Shapes or Drag.Grip) Editor?.EndDrag(keep: false);
        _overlay.InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _cursor = null;
        if (_drag == Drag.None)
        {
            _landing = null;
            if (_fieldUse != FieldUse.Point) _snap = null;
        }

        _overlay.InvalidateVisual();
    }

    // --- Keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsLinking || e.OriginalSource != this || Editor is not { } editor) return;
        var isPlain = Keyboard.Modifiers == ModifierKeys.None;
        e.Handled = e.Key switch
        {
            Key.Escape when _drag != Drag.None => Cancel(),
            // No other key while the mouse holds something.
            _ when _drag != Drag.None => true,
            Key.Escape or Key.Enter when _points.Count > 0 => Forget(),
            Key.Tab when isPlain && CanTypePoint && _snap is not null => Type(),
            Key.Delete or Key.Back => editor.DeleteSelection(),
            Key.Left when isPlain => Nudge(-1, 0),
            Key.Right when isPlain => Nudge(1, 0),
            Key.Up when isPlain => Nudge(0, -1),
            Key.Down when isPlain => Nudge(0, 1),
            Key.A when Keyboard.Modifiers == ModifierKeys.Control && editor.Tool == EditTool.Select => All(),
            _ => false,
        };

        // Handled even with nothing selected, because an arrow key would move the focus away.
        bool Nudge(int right, int down)
        {
            editor.Nudge(right, down);
            return true;
        }

        bool Cancel()
        {
            ReleaseMouseCapture();
            return true;
        }

        bool Forget()
        {
            ForgetBegun();
            return true;
        }

        bool Type()
        {
            OpenPoint("");
            return true;
        }

        bool All()
        {
            editor.SelectAll();
            return true;
        }
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (IsLinking || e.OriginalSource != this || !CanTypePoint || e.Text is not [var c] || !(char.IsDigit(c) || c is '.' or ',')) return;
        OpenPoint(e.Text);
        e.Handled = true;
    }

    // --- Placing points

    /// <summary>Works out where a click here would land.</summary>
    private void FindTarget(SymbolEditorViewModel editor, Point at)
    {
        SketchPoint? from = editor.Tool == EditTool.Line && _points.Count > 0 || editor.Tool == EditTool.Arc && _points.Count == 1
            ? _points[_points.Count - 1] : null;
        // With a length typed the mouse only gives the direction, which the grid would spoil.
        _snap = editor.SnapTo(ToDrawing(at), Reach, from, usesGrid: _fieldUse != FieldUse.Point);
        if (_fieldUse != FieldUse.Point) return;
        var (length, angle) = Measured(_points[_points.Count - 1], _snap.Value.At);
        _field.Fill(editor.LengthText(length), editor.AngleText(angle));
    }

    private void Place(SymbolEditorViewModel editor, SketchPoint at)
    {
        var last = _points.Count > 0 ? _points[_points.Count - 1] : at;
        switch (editor.Tool)
        {
            case EditTool.Line when _points.Count > 0:
                if (!editor.AddLine(last, at)) return;
                _points.Add(at);
                if (_points.Count > 3 && Measured(_points[0], at).Length < 0.01) _points.Clear(); // closed
                break;
            case EditTool.Arc when _points.Count == 2:
                if (!editor.AddArc(_points[0], _points[1], at)) return;
                _points.Clear();
                break;
            case EditTool.Circle when _points.Count > 0:
                if (!editor.AddCircle(last, Measured(last, at).Length)) return;
                _points.Clear();
                break;
            case EditTool.Text:
                if (editor.AddText(at)) TextEditRequested?.Invoke();
                return;
            default:
                if (_points.Count == 0 || Measured(last, at).Length > 0.01) _points.Add(at);
                break;
        }

        CloseField();
        if (_cursor is { } cursor) FindTarget(editor, cursor);
        _overlay.InvalidateVisual();
    }

    private (double X, double Y, Side Side) SnapPort(SymbolEditorViewModel editor, Point at)
    {
        var (x, y) = ToSymbol(at);
        return editor.Snap(x, y, Reach);
    }

    private SketchGrip? GripAt(Point at)
    {
        if (Editor is not { } editor) return null;
        SketchGrip? nearest = null;
        var distance = 8.0;
        foreach (var grip in editor.Grips)
        {
            var d = (ToScreen(grip.At) - at).Length;
            if (d <= distance) (nearest, distance) = (grip, d);
        }

        return nearest;
    }

    /// <summary>Whether the tip of the selected port's arrow is here.</summary>
    private bool TipAt(Point at) => Editor is { SelectedPort: >= 0 } editor && editor.SelectedPort < Ports.Count
        && (LineOf(Ports[editor.SelectedPort]).Tip - at).Length <= GrabDistance;

    // --- Drawing

    private void DrawSelection(DrawingContext dc, SymbolEditorViewModel editor)
    {
        var mark = GlyphDrawing.ToBrush(Palette.MapLine(MarkColor));
        if (_drag == Drag.None && editor.Tool == EditTool.Select && _cursor is { } at && GripAt(at) is null
            && ValueAt(at) is null && PortAt(at) < 0
            && editor.ShapeAt(ToDrawing(at), Reach) is { } id && !editor.SelectedShapes.Contains(id) && editor.Shape(id) is { } hovered)
        {
            DrawShape(dc, hovered, mark, 1);
        }

        foreach (var shape in editor.SelectedSketch) DrawShape(dc, shape, mark, 2);
        foreach (var grip in editor.Grips) DrawGrip(dc, ToScreen(grip.At));

        if (_drag == Drag.Window && _hasMoved && _cursor is { } to)
        {
            // Dashed when it takes all it touches, as in Revit.
            var isTouching = to.X < _pressed.X;
            var pen = new Pen(mark, 1) { DashStyle = isTouching ? DashStyles.Dash : DashStyles.Solid };
            dc.DrawRectangle(null, pen, new Rect(_pressed, to));
        }
    }

    private void DrawShape(DrawingContext dc, SketchShape shape, System.Windows.Media.Brush brush, double thickness)
    {
        if (shape is SketchText text)
        {
            var size = GlyphDrawing.CreateText(text.Format, text.Size).DesiredSize;
            var center = ToScreen(text.At);
            var half = new Vector(size.Width / 2 * _zoom + 2, size.Height / 2 * _zoom + 1);
            dc.DrawRectangle(null, new Pen(brush, thickness) { DashStyle = DashStyles.Dash }, new Rect(center - half, center + half));
            return;
        }

        DrawData(dc, shape.Data, new Pen(brush, thickness / _zoom));
    }

    /// <summary>Draws path data of the drawing. The pen is in units of the drawing too.</summary>
    private void DrawData(DrawingContext dc, string data, Pen pen)
    {
        dc.PushTransform(new MatrixTransform(_zoom, 0, 0, _zoom, _zero.X, _zero.Y));
        dc.DrawGeometry(null, pen, Geometry.Parse(data));
        dc.Pop();
    }

    private void DrawGrip(DrawingContext dc, Point at) => dc.DrawRectangle(
        GlyphDrawing.ToBrush(Palette.Background), new Pen(GlyphDrawing.ToBrush(Palette.MapLine(MarkColor)), 1.5), new Rect(at.X - 4, at.Y - 4, 8, 8));

    /// <summary>Draws what is being placed, with its measurements, and why it lands where it does.</summary>
    private void DrawBegun(DrawingContext dc, SymbolEditorViewModel editor)
    {
        if (_snap is not { } snap) return;
        if (_points.Count > 0)
        {
            var pen = new Pen(GlyphDrawing.ToBrush(Palette.MapLine(MarkColor)), 2) { DashStyle = DashStyles.Dash };
            var last = _points[_points.Count - 1];
            var target = Target(out _) ?? snap.At;
            Point from = ToScreen(last), to = ToScreen(target);
            var (length, angle) = Measured(last, target);
            var label = $"{editor.LengthText(length)}  \u2220 {editor.AngleText(angle)}";
            if (editor.Tool == EditTool.Circle)
            {
                dc.DrawEllipse(null, pen, from, length * _zoom, length * _zoom);
                dc.DrawLine(new Pen(pen.Brush, 1), from, to);
                label = "R " + editor.LengthText(length);
            }
            else if (editor.Tool == EditTool.Arc && _points.Count == 2)
            {
                var arc = SymbolSession.ArcThrough(_points[0], last, target);
                if (arc is null) dc.DrawLine(pen, ToScreen(_points[0]), from);
                else DrawData(dc, arc.Data, new Pen(pen.Brush, 2 / _zoom) { DashStyle = DashStyles.Dash });
                DrawGrip(dc, ToScreen(_points[0]));
                label = arc is null ? "" : "R " + editor.LengthText(arc.RadiusX);
            }
            else
            {
                dc.DrawLine(pen, from, to);
            }

            DrawGrip(dc, from);
            if (label.Length > 0 && _fieldUse != FieldUse.Point) DrawLabel(dc, label, to);
        }

        if (snap.GuideFrom is { } guide)
        {
            dc.DrawLine(new Pen(GlyphDrawing.ToBrush(Palette.MapLine(SnapColor)), 1) { DashStyle = DashStyles.Dot }, ToScreen(guide), ToScreen(snap.At));
        }

        DrawSnap(dc, snap.Kind, ToScreen(snap.At));
    }

    private void DrawLabel(DrawingContext dc, string label, Point at)
    {
        var text = Text(label, Theme("SbAccentText"));
        var place = new Rect(at.X + 16, at.Y + 14, text.Width + 12, text.Height + 6);
        if (place.Right > ActualWidth) place.X = at.X - 16 - place.Width;
        if (place.Bottom > ActualHeight) place.Y = at.Y - 14 - place.Height;
        dc.DrawRoundedRectangle(Theme("SbAccent"), null, place, 3, 3);
        dc.DrawText(text, new Point(place.X + 6, place.Y + 3));
    }

    /// <summary>The usual CAD marks: a square for an end, a triangle for a middle, a circle for a centre and so on.</summary>
    private void DrawSnap(DrawingContext dc, SnapKind kind, Point at)
    {
        const double r = 6;
        var pen = new Pen(GlyphDrawing.ToBrush(Palette.MapLine(SnapColor)), 2);
        switch (kind)
        {
            case SnapKind.End:
                dc.DrawRectangle(null, pen, new Rect(at.X - r, at.Y - r, 2 * r, 2 * r));
                break;
            case SnapKind.Middle:
                Lines(true, (-r, r * 0.8), (r, r * 0.8), (0, -r));
                break;
            case SnapKind.Center:
                dc.DrawEllipse(null, pen, at, r, r);
                break;
            case SnapKind.Quadrant:
                Lines(true, (-r, 0), (0, -r), (r, 0), (0, r));
                break;
            case SnapKind.Intersection:
                Lines(false, (-r, -r), (r, r));
                Lines(false, (-r, r), (r, -r));
                break;
            case SnapKind.Perpendicular:
                Lines(false, (-r, -r), (-r, r), (r, r));
                Lines(false, (-r, 0), (0, 0), (0, r));
                break;
            case SnapKind.Tangent:
                dc.DrawEllipse(null, pen, at, r * 0.8, r * 0.8);
                Lines(false, (-r, -r * 0.8), (r, -r * 0.8));
                break;
            case SnapKind.OnLine:
                Lines(true, (-r, -r), (r, -r), (-r, r), (r, r));
                break;
            case SnapKind.Grid:
                Lines(false, (-r / 2, 0), (r / 2, 0));
                Lines(false, (0, -r / 2), (0, r / 2));
                break;
            case SnapKind.Angle:
                dc.DrawEllipse(pen.Brush, null, at, 3, 3);
                break;
        }

        void Lines(bool isClosed, params (double X, double Y)[] points)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(at.X + points[0].X, at.Y + points[0].Y), false, isClosed);
                g.PolyLineTo(points.Skip(1).Select(p => new Point(at.X + p.X, at.Y + p.Y)).ToList(), true, false);
            }

            dc.DrawGeometry(null, pen, geometry);
        }
    }
}
