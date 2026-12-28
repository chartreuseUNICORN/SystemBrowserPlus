using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SbPlus.Core.Symbols.Editing;
using Color = Microsoft.Msagl.Drawing.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace SbPlus.Revit.UI.Controls;

/// <summary>Dimensions on the drawing, and the field to type one or the place of a point.</summary>
public sealed partial class SymbolCanvas
{
    private const double DimensionOffset = 26;

    private enum FieldUse { None, Dimension, Point }

    private readonly SymbolCanvasField _field = new();
    private FieldUse _fieldUse;
    private SketchDimension? _edited;

    /// <summary>Where each value was drawn, to click it.</summary>
    private readonly List<(Rect Place, SketchDimension Dimension)> _values = [];

    private void AddField()
    {
        Children.Add(_field);
        _field.Accepted += AcceptField;
        _field.Cancelled += () => CloseField();
        _field.Typed += () => _overlay.InvalidateVisual();
        // A click elsewhere accepts a dimension too, as in every other field.
        _field.LostFocus += (_, _) =>
        {
            if (_fieldUse == FieldUse.Dimension) FinishField(takesFocus: false);
        };
    }

    private SketchDimension? ValueAt(Point at)
    {
        var index = _values.FindLastIndex(v => v.Place.Contains(at));
        return index < 0 ? null : _values[index].Dimension;
    }

    private void OpenDimension(Rect place, SketchDimension dimension)
    {
        _edited = dimension;
        _fieldUse = FieldUse.Dimension;
        PlaceField(new Point(place.X - 6, place.Y - 4));
        _field.Open(dimension.Kind == DimensionKind.Angle ? "Angle" : "Length", Editor!.ValueText(dimension), null, typed: false);
        _overlay.InvalidateVisual();
    }

    /// <summary>Opens the fields for the point being placed.</summary>
    /// <param name="typed">What the user typed already.</param>
    private void OpenPoint(string typed)
    {
        if (Editor is not { } editor || _fieldUse != FieldUse.None || !CanTypePoint || _snap is null) return;
        var (length, angle) = Measured(_points[_points.Count - 1], _snap.Value.At);
        _fieldUse = FieldUse.Point;
        var at = ToScreen(_snap.Value.At);
        PlaceField(new Point(at.X + 14, at.Y + 14));
        _field.Open(editor.Tool == EditTool.Circle ? "Radius" : "Length", typed.Length > 0 ? typed : editor.LengthText(length),
            editor.Tool == EditTool.Circle ? null : editor.AngleText(angle), typed.Length > 0);
        _overlay.InvalidateVisual();
    }

    private void PlaceField(Point at)
    {
        Canvas.SetLeft(_field, Math.Max(RulerSize, Math.Min(at.X, ActualWidth - 170)));
        Canvas.SetTop(_field, Math.Max(RulerSize, Math.Min(at.Y, ActualHeight - 60)));
    }

    /// <param name="takesFocus">Whether the drawing gets the focus; not when it is on its way to something else.</param>
    private void CloseField(bool takesFocus = true)
    {
        if (_fieldUse == FieldUse.None) return;
        _fieldUse = FieldUse.None; // before the focus moves, which would accept it
        _edited = null;
        if (takesFocus && _field.IsKeyboardFocusWithin) Focus();
        _field.Close();
        _overlay.InvalidateVisual();
    }

    private void AcceptField()
    {
        if (Editor is not { } editor) return;
        if (_fieldUse == FieldUse.Dimension && _edited is { } dimension)
        {
            if (editor.SetDimension(dimension, _field.First) is { } reason) _field.ShowReason(reason);
            else CloseField();
        }
        else if (_fieldUse == FieldUse.Point)
        {
            if (Target(out var why) is { } target) Place(editor, target);
            else _field.ShowReason(why);
        }
    }

    /// <summary>Accepts a dimension that is still being typed, before something else happens. A wrong one is dropped.</summary>
    public void FinishField(bool takesFocus = true)
    {
        if (_fieldUse != FieldUse.Dimension || _edited is not { } dimension || Editor is not { } editor) return;
        var text = _field.First;
        CloseField(takesFocus);
        if (editor.SetDimension(dimension, text) is not { } reason) return;
        editor.Tell(reason);
        editor.InputRefused = true;
    }

    /// <summary>The point the mouse and the fields say, or null when a field cannot be read.</summary>
    private SketchPoint? Target(out string? why)
    {
        why = null;
        if (_snap is not { } snap) return null;
        if (_fieldUse != FieldUse.Point || Editor is not { } editor) return snap.At;

        var from = _points[_points.Count - 1];
        var (length, angle) = Measured(from, snap.At);
        if (_field.IsFirstTyped && (!editor.TryParseLength(_field.First, out length) || length <= 0))
        {
            why = editor.IsMetric ? "Enter a length, such as 19 mm." : "Enter a length, such as 3/4.";
            return null;
        }

        if (_field.IsSecondTyped && !editor.TryParseAngle(_field.Second, out angle))
        {
            why = "Enter an angle, such as 45.";
            return null;
        }

        if (!_field.IsFirstTyped && !_field.IsSecondTyped) return snap.At;
        var radians = angle * Math.PI / 180;
        return new SketchPoint(from.X + length * Math.Cos(radians), from.Y - length * Math.Sin(radians));
    }

    /// <summary>Length and angle of a line, the angle counterclockwise as seen on the screen.</summary>
    private static (double Length, double Angle) Measured(SketchPoint from, SketchPoint to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        var angle = Math.Atan2(-dy, dx) * 180 / Math.PI;
        return (Math.Sqrt(dx * dx + dy * dy), angle < -0.05 ? angle + 360 : angle);
    }

    // --- Drawing them

    private void DrawDimensions(DrawingContext dc, SymbolEditorViewModel editor)
    {
        _values.Clear();
        if (_drag == Drag.Window) return;
        var half = new Vector(Drawing!.Glyph.Width / 2 * Scale, Drawing.Glyph.Height / 2 * Scale);
        var box = new Rect(Center - half, Center + half);
        var outer = box; // with the names of the ports, which the overall dimensions stay clear of
        foreach (var label in _portLabels) outer.Union(label);
        var pen = new Pen(GlyphDrawing.ToBrush(Palette.MapLine(LineColor)), 1);

        foreach (var d in editor.Dimensions)
        {
            Point from = ToScreen(d.From), to = ToScreen(d.To);
            var text = editor.ValueText(d);
            switch (d.Kind)
            {
                case DimensionKind.Width:
                    var y = Math.Max(RulerSize + 14, outer.Top - 16);
                    var wide = Text(text, MarkColor);
                    DrawLength(new Point(from.X, y), new Point(to.X, y), new Point(from.X, box.Top), new Point(to.X, box.Top), text, d,
                        Clear(from.X, to.X, ActualWidth, wide.Width + 8, at => Around(at, y, wide)), y);
                    break;
                case DimensionKind.Height:
                    var tall = Text(text, MarkColor);
                    // To the left when the names on the right leave no room for it.
                    var isLeft = outer.Right + 24 > ActualWidth - 34 && outer.Left - 34 >= RulerSize + 34;
                    var x = isLeft ? outer.Left - 34 : Math.Min(ActualWidth - 34, outer.Right + 24);
                    var edge = isLeft ? box.Left : box.Right;
                    DrawLength(new Point(x, from.Y), new Point(x, to.Y), new Point(edge, from.Y), new Point(edge, to.Y), text, d,
                        x, Clear(from.Y, to.Y, ActualHeight, tall.Height + 2, at => Around(x, at, tall)));
                    break;
                case DimensionKind.Angle when d.Center is { } corner:
                    DrawAngle(ToScreen(corner), from, to, text, d);
                    break;
                case DimensionKind.Radius when d.Center is { } middle:
                    var center = ToScreen(middle);
                    var rim = (to - center).Length >= (from - center).Length ? to : from;
                    dc.DrawLine(pen, center, rim);
                    DrawTick(rim, rim - center);
                    DrawValue("R " + text, center + (rim - center) * 0.55, new Vector(0, 1), d);
                    break;
                case DimensionKind.Distance:
                    DrawLength(from, to, from, to, text, d, (from.X + to.X) / 2, (from.Y + to.Y) / 2);
                    break;
                default:
                    var along = to - from;
                    if (along.Length < 1) break;
                    var away = new Vector(-along.Y, along.X) / along.Length;
                    var mid = from + along / 2;
                    var side = (mid - Center) * away;
                    if (side < -0.5 || (Math.Abs(side) <= 0.5 && away.Y > 0)) away = -away;
                    away *= DimensionOffset;
                    DrawLength(from + away, to + away, from, to, text, d, mid.X + away.X, mid.Y + away.Y);
                    break;
            }
        }

        // The middle of the part that shows, so that a value can be clicked however far the user zoomed in.
        static double InView(double a, double b, double size)
        {
            double low = Math.Max(RulerSize, Math.Min(a, b)), high = Math.Min(size, Math.Max(a, b));
            return low < high ? (low + high) / 2 : (a + b) / 2;
        }

        // As near to the middle as the names of the ports allow.
        double Clear(double a, double b, double size, double length, Func<double, Rect> place)
        {
            var middle = InView(a, b, size);
            var room = (Math.Min(size, Math.Max(a, b)) - Math.Max(RulerSize, Math.Min(a, b)) - length) / 2;
            for (var off = 0.0; off <= Math.Max(0, room); off += 4)
            {
                if (IsFree(place(middle - off))) return middle - off;
                if (IsFree(place(middle + off))) return middle + off;
            }

            return middle;

            bool IsFree(Rect rect) => !_portLabels.Any(rect.IntersectsWith);
        }

        static Rect Around(double x, double y, System.Windows.Media.FormattedText text) =>
            new(x - text.Width / 2 - 4, y - text.Height / 2 - 1, text.Width + 8, text.Height + 2);

        void DrawLength(Point a, Point b, Point fromA, Point fromB, string text, SketchDimension d, double textX, double textY)
        {
            Witness(fromA, a);
            Witness(fromB, b);
            dc.DrawLine(pen, a, b);
            DrawTick(a, b - a);
            DrawTick(b, b - a);
            var along = b - a;
            var across = along.Length > 0.1 ? new Vector(-along.Y, along.X) / along.Length : new Vector(0, 1);
            if (across.Y < 0 || (across.Y == 0 && across.X < 0)) across = -across;
            var at = new Point(textX, textY);
            var size = Text(text, LineColor);
            // A short one has its value beside it.
            var room = Math.Abs(along.X) >= Math.Abs(along.Y) ? size.Width : size.Height;
            if (along.Length < room + 14) at += across * (Math.Abs(across.X) > Math.Abs(across.Y) ? size.Width / 2 + 10 : size.Height / 2 + 7);
            DrawValue(text, at, across, d);
        }

        void Witness(Point start, Point end)
        {
            var way = end - start;
            if (way.Length < 8) return;
            way.Normalize();
            dc.DrawLine(pen, start + way * 4, end + way * 4);
        }

        void DrawTick(Point at, Vector along)
        {
            if (along.Length < 0.1) return;
            along.Normalize();
            var slash = (along + new Vector(along.Y, -along.X)) * 3.5;
            dc.DrawLine(new Pen(pen.Brush, 1.5), at - slash, at + slash);
        }

        void DrawAngle(Point corner, Point a, Point b, string text, SketchDimension d)
        {
            const double radius = 38;
            double start = Degrees(a - corner), turn = Degrees(b - corner) - start;
            while (turn > 180) turn -= 360;
            while (turn <= -180) turn += 360;
            // The one of the two angles that has this value.
            if (Math.Abs(Math.Abs(turn) - d.Value) > 1 && Math.Abs(360 - Math.Abs(turn) - d.Value) < 1) turn -= Math.Sign(turn) * 360;
            dc.DrawLine(new Pen(pen.Brush, 1) { DashStyle = DashStyles.Dot }, corner, OnArc(start, radius + 8));
            if (Math.Abs(turn) > 0.5)
            {
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(OnArc(start, radius), false, false);
                    g.ArcTo(OnArc(start + turn, radius), new Size(radius, radius), 0, Math.Abs(turn) > 180,
                        turn > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                }

                dc.DrawGeometry(null, pen, arc);
            }

            DrawValue(text, OnArc(start + turn / 2, radius + 20), new Vector(0, 1), d);

            static double Degrees(Vector v) => Math.Atan2(v.Y, v.X) * 180 / Math.PI;
            Point OnArc(double degrees, double r) =>
                corner + new Vector(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * r;
        }

        void DrawValue(string text, Point at, Vector aside, SketchDimension d)
        {
            var shown = Text(text, MarkColor);
            Rect place;
            for (var tries = 0; ; tries++)
            {
                place = new Rect(at.X - shown.Width / 2 - 4, at.Y - shown.Height / 2 - 1, shown.Width + 8, shown.Height + 2);
                if (tries == 6 || !_values.Any(v => v.Place.IntersectsWith(place))) break;
                at += aside * (place.Height + 2);
            }

            var isHovered = _drag == Drag.None && editor.Tool == EditTool.Select && _cursor is { } cursor && place.Contains(cursor);
            dc.DrawRoundedRectangle(GlyphDrawing.ToBrush(Palette.Background),
                isHovered ? new Pen(GlyphDrawing.ToBrush(Palette.MapLine(MarkColor)), 1.5) : null, place, 3, 3);
            dc.DrawText(shown, new Point(place.X + 4, place.Y + 1));
            _values.Add((place, d));
        }
    }
}
