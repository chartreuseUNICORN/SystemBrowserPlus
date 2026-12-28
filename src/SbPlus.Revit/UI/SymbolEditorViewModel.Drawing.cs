using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;

namespace SbPlus.Revit.UI;

/// <summary>
/// The drawing tools. Points are in drawing coordinates; the canvas turns the mouse into them and keeps
/// what is only begun, such as a line without its end.
/// </summary>
public sealed partial class SymbolEditorViewModel
{
    /// <summary>Height of new text: 3/32 inch on paper.</summary>
    private const double NewTextSize = 9;

    // --- Tools

    [ObservableProperty] private EditTool _tool;

    partial void OnToolChanged(EditTool value) => ShowDrawing();

    public bool IsSelectTool => Tool == EditTool.Select;
    public bool IsLineTool => Tool == EditTool.Line;
    public bool IsArcTool => Tool == EditTool.Arc;
    public bool IsCircleTool => Tool == EditTool.Circle;
    public bool IsFillTool => Tool == EditTool.Fill;
    public bool IsTextTool => Tool == EditTool.Text;
    public bool IsPortTool => Tool == EditTool.Port;
    public bool IsPickColorTool => Tool == EditTool.PickColor;

    public string Hint => Tool switch
    {
        EditTool.Line => "Click the ends of the lines. Type a length, Tab, then an angle. Enter, Esc or a double click ends.",
        EditTool.Arc => "Click the start, the end, then a point the arc goes through.",
        EditTool.Circle => "Click the center, then a point on the circle, or type its radius.",
        EditTool.Fill => "Click inside a closed shape.",
        EditTool.Text => "Click where the middle of the text goes.",
        EditTool.Port => "Click anywhere on or in the symbol. Esc ends.",
        EditTool.PickColor => "Click the background color in the picture. Esc cancels.",
        _ when HasSelectedPort => "Drag the dot to move the edge port, or the arrow tip to turn its line. Delete removes it.",
        _ when SelectedShapes.Count > 0 => "Click a dimension to change it. Drag the lines or their grips. Arrow keys move one grid step.",
        _ => "Click a line, text or edge port, or drag a window around several.",
    };

    [RelayCommand]
    private void SetTool(EditTool tool)
    {
        // A second click on Pick color switches it off.
        tool = tool == EditTool.PickColor && Tool == tool ? EditTool.Select : tool;
        if (tool != EditTool.Select && tool != Tool)
        {
            Select([]);
            SelectedPort = -1;
        }

        Tool = tool;
        // Always, because a click on a toggle button changes it even when the tool stays.
        OnPropertyChanged(nameof(IsSelectTool));
        OnPropertyChanged(nameof(IsLineTool));
        OnPropertyChanged(nameof(IsArcTool));
        OnPropertyChanged(nameof(IsCircleTool));
        OnPropertyChanged(nameof(IsFillTool));
        OnPropertyChanged(nameof(IsTextTool));
        OnPropertyChanged(nameof(IsPortTool));
        OnPropertyChanged(nameof(IsPickColorTool));
        OnPropertyChanged(nameof(Hint));
    }

    /// <summary>What Esc does. False when there was nothing to leave.</summary>
    public bool Escape()
    {
        if (IsPicking) IsPicking = false;
        else if (Tool != EditTool.Select) SetTool(EditTool.Select);
        else if (SelectedPort >= 0) SelectedPort = -1;
        else if (SelectedShapes.Count > 0) Select([]);
        else return false;
        return true;
    }

    // --- View

    /// <summary>Raised when another symbol opens, to show all of it.</summary>
    public event Action? ViewReset;

    private double _viewScale = 1;

    /// <summary>How many times larger than on paper the drawing is shown.</summary>
    public double ViewScale
    {
        get => _viewScale;
        set
        {
            if (SetProperty(ref _viewScale, value)) OnPropertyChanged(nameof(ViewScaleText));
        }
    }

    public string ViewScaleText => $"Shown at {ViewScale.ToString(ViewScale < 10 ? "0.#" : "0", CultureInfo.CurrentCulture)}\u00D7 paper size";

    /// <summary>Distance between grid points.</summary>
    public double GridStep => PaperLength.GridStep(IsMetric);

    // --- Snapping

    [ObservableProperty] private bool _snapsToGrid = true;
    [ObservableProperty] private bool _snapsToPoints = true;
    [ObservableProperty] private bool _snapsToAngles = true;

    /// <param name="from">Where the line being drawn starts.</param>
    /// <param name="except">Shapes that are being moved.</param>
    public SnapPoint SnapTo(
        SketchPoint at, double reach, SketchPoint? from = null, IReadOnlyList<int>? except = null, bool usesGrid = true) =>
        _session.SnapTo(at.X, at.Y, new SnapOptions(
            reach, from, except, SnapsToGrid && usesGrid ? GridStep : 0, SnapsToAngles ? 15 : 0, SnapsToPoints));

    /// <summary>
    /// Where a shape lands that is held at one of its points. When nothing else is near, it moves by whole
    /// grid steps, so that what was on the grid stays on it.
    /// </summary>
    public SnapPoint SnapMove(SketchPoint held, SketchPoint at, double reach, IReadOnlyList<int> except)
    {
        var snap = _session.SnapTo(at.X, at.Y, new SnapOptions(reach, held, except, 0, SnapsToAngles ? 90 : 0, SnapsToPoints));
        if (!SnapsToGrid || snap.Kind is not (SnapKind.None or SnapKind.Angle)) return snap;
        return snap with { At = new SketchPoint(held.X + Steps(snap.At.X - held.X), held.Y + Steps(snap.At.Y - held.Y)) };

        double Steps(double distance) => Math.Round(distance / GridStep) * GridStep;
    }

    /// <summary>The point of a shape that the mouse holds: an end or centre when one is near, else where it was pressed.</summary>
    public SketchPoint HeldPoint(SketchPoint at, double reach, IReadOnlyList<int> shapes)
    {
        var near = _session.Grips(shapes).Select(g => g.At).Where(p => Distance(p, at) <= reach).OrderBy(p => Distance(p, at)).ToList();
        return near.Count > 0 ? near[0] : at;
    }

    /// <summary>These shapes and those whose ends go along with theirs, which are nothing to snap to while they move.</summary>
    public IReadOnlyList<int> MovingWith(IReadOnlyList<int> shapes, SketchGrip? grip = null)
    {
        var ends = grip is { Kind: GripKind.Start or GripKind.End } one ? [one] : _session.Grips(shapes).Where(IsEnd).ToList();
        var others = _session.Grips(_session.Shapes.Select(s => s.Id).ToList())
            .Where(g => IsEnd(g) && ends.Any(e => Distance(e.At, g.At) < 0.01)).Select(g => g.Shape);
        return shapes.Concat(others).Distinct().ToList();

        static bool IsEnd(SketchGrip g) => g.Kind is GripKind.Start or GripKind.End;
    }

    private static double Distance(SketchPoint a, SketchPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // --- Selection

    public IReadOnlyList<int> SelectedShapes { get; private set; } = [];

    public IReadOnlyList<SketchShape> SelectedSketch => _session.Shapes.Where(s => SelectedShapes.Contains(s.Id)).ToList();

    public SketchShape? Shape(int id) => _session.Shapes.FirstOrDefault(s => s.Id == id);

    public int? ShapeAt(SketchPoint at, double reach) => _session.ShapeAt(at.X, at.Y, reach);

    public IReadOnlyList<int> ShapesIn(SketchPoint corner, SketchPoint opposite, bool touching) => _session.ShapesIn(corner, opposite, touching);

    /// <summary>Selects shapes in place of what was selected. The first one stays where it is when they are aligned.</summary>
    public void Select(IReadOnlyList<int> shapes)
    {
        if (shapes.SequenceEqual(SelectedShapes)) return;
        SelectedShapes = shapes;
        if (shapes.Count > 0) SelectedPort = -1;
        ForgetMeasurements();
        TellSelection();
    }

    /// <summary>Adds shapes to the selection.</summary>
    public void AddToSelection(IReadOnlyList<int> shapes) => Select(SelectedShapes.Union(shapes).ToList());

    /// <summary>Adds a shape to the selection, or takes it out.</summary>
    public void Toggle(int shape) =>
        Select(SelectedShapes.Contains(shape) ? SelectedShapes.Where(s => s != shape).ToList() : [.. SelectedShapes, shape]);

    public void SelectAll() => Select(_session.Shapes.Select(s => s.Id).ToList());

    private void TellSelection()
    {
        OnPropertyChanged(nameof(SelectedShapes));
        OnPropertyChanged(nameof(HasSelectedText));
        OnPropertyChanged(nameof(TextFormat));
        OnPropertyChanged(nameof(TextHeight));
        OnPropertyChanged(nameof(Hint));
        AlignCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Drops what an undo or a deletion took away from the selection.</summary>
    private void KeepSelection()
    {
        if (SelectedShapes.Count == 0) return;
        var there = _session.Shapes.Select(s => s.Id).ToList();
        if (!SelectedShapes.All(there.Contains)) Select(SelectedShapes.Where(there.Contains).ToList());
    }

    // --- What shows at the selection, kept because the canvas asks each time the mouse moves

    private IReadOnlyList<SketchGrip>? _grips;
    private IReadOnlyList<SketchDimension>? _dimensions;

    public IReadOnlyList<SketchGrip> Grips => _grips ??= SelectedShapes.Count == 0 ? [] : _session.Grips(SelectedShapes);

    /// <summary>The measurements of the selection, or of the whole drawing.</summary>
    public IReadOnlyList<SketchDimension> Dimensions => _dimensions ??= _session.Dimensions(SelectedShapes);

    private void ForgetMeasurements()
    {
        _grips = null;
        _dimensions = null;
    }

    // --- Drawing. Each returns whether it was done; else the footer says why not.

    public bool AddLine(SketchPoint start, SketchPoint end) => Try(() => _session.AddLine(start, end));

    public bool AddArc(SketchPoint start, SketchPoint end, SketchPoint through) => Try(() => _session.AddArc(start, end, through));

    public bool AddCircle(SketchPoint center, double radius) => Try(() => _session.AddCircle(center, radius));

    /// <summary>Adds text and selects it, to type what it says.</summary>
    public bool AddText(SketchPoint at)
    {
        var text = 0;
        if (!Try(() => text = _session.AddText(at, "{Mark}", NewTextSize))) return false;
        SetTool(EditTool.Select);
        Select([text]);
        return true;
    }

    private bool Try(Action change)
    {
        if (InputRefused) return false;
        Do(change);
        return !InputRefused;
    }

    /// <summary>Deletes what is selected. False when nothing is.</summary>
    public bool DeleteSelection()
    {
        if (SelectedPort >= 0) RemovePort();
        else if (SelectedShapes.Count > 0) Do(() => _session.Delete(SelectedShapes));
        else return false;
        return true;
    }

    /// <summary>Moves what is selected by grid steps.</summary>
    public void Nudge(int right, int down)
    {
        double dx = right * GridStep, dy = down * GridStep;
        if (SelectedPort >= 0)
        {
            var port = _session.Glyph.Ports[SelectedPort];
            MovePort(SelectedPort, port.X + dx, port.Y + dy);
        }
        else if (SelectedShapes.Count > 0)
        {
            Do(() => _session.Move(SelectedShapes, dx, dy));
        }
    }

    // --- Dragging

    /// <summary>Whether the drawing changes with the mouse. It is one step of undo in the end.</summary>
    public bool IsDragging { get; private set; }

    public bool BeginDrag()
    {
        if (InputRefused || IsDragging) return false;
        CommitOptions();
        Message = null;
        _session.BeginDrag();
        IsDragging = true;
        return true;
    }

    public void DragShapes(double dx, double dy) => Drag(() => _session.Move(SelectedShapes, dx, dy));

    public void DragGrip(SketchGrip grip, SketchPoint to) => Drag(() => _session.MoveGrip(grip, to.X, to.Y));

    private void Drag(Action change)
    {
        if (!IsDragging) return;
        try
        {
            change();
            Message = null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Message = ex.Message; // the drawing stays as it was until the mouse is somewhere else
        }
    }

    public void EndDrag(bool keep)
    {
        if (!IsDragging) return;
        IsDragging = false;
        Message = null;
        _session.EndDrag(keep);
        Refresh();
    }

    // --- Fill

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBodyFill), nameof(IsSolidFill), nameof(IsNoFill))]
    private GlyphFill _fillKind = GlyphFill.Body;

    public bool IsBodyFill { get => FillKind == GlyphFill.Body; set { if (value) FillKind = GlyphFill.Body; } }
    public bool IsSolidFill { get => FillKind == GlyphFill.Solid; set { if (value) FillKind = GlyphFill.Solid; } }
    public bool IsNoFill { get => FillKind == GlyphFill.None; set { if (value) FillKind = GlyphFill.None; } }

    public void FillAt(SketchPoint at) => Do(() => _session.Fill(at.X, at.Y, FillKind));

    // --- Text

    private SketchText? SelectedText => SelectedShapes is [var id] ? Shape(id) as SketchText : null;

    public bool HasSelectedText => SelectedText is not null;

    public string TextFormat
    {
        get => SelectedText?.Format ?? "";
        set
        {
            if (SelectedText is not { } text || value == text.Format) return;
            Do(() => _session.EditText(text.Id,
                string.IsNullOrWhiteSpace(value) ? throw new FormatException("Type some text, or delete it.") : value.Trim(), text.Size));
        }
    }

    public string TextHeight
    {
        get => SelectedText is { } text ? SizeText(text.Size) : "";
        set
        {
            if (SelectedText is { } text) SetSize(value, TextHeight, size => _session.EditText(text.Id, text.Format, size));
        }
    }

    /// <summary>Parameters that are often on a symbol. Any other can be typed between braces.</summary>
    public IReadOnlyList<string> TextParameters { get; } = ["Mark", "Type Mark", "Model", "Manufacturer", "Description", "Comments", "Type Comments"];

    // --- Align

    [RelayCommand(CanExecute = nameof(CanAlign))]
    private void Align(AlignKind kind) => Do(() => _session.Align(kind, SelectedShapes));

    private bool CanAlign(AlignKind kind) =>
        SelectedShapes.Count >= (kind is AlignKind.Horizontal or AlignKind.Vertical ? 1 : 2);

    // --- Dimensions

    public string LengthText(double units) => PaperLength.Format(units, IsMetric);

    public string AngleText(double degrees) => $"{(Math.Round(degrees, 1) + 0.0).ToString(CultureInfo.CurrentCulture)}\u00B0";

    /// <summary>The value of a measurement as the user changes it.</summary>
    public string ValueText(SketchDimension dimension) =>
        dimension.Kind == DimensionKind.Angle ? AngleText(dimension.Value) : LengthText(dimension.Value);

    public bool TryParseLength(string text, out double units) => PaperLength.TryParse(text, IsMetric, out units);

    public bool TryParseAngle(string text, out double degrees)
    {
        text = text.Trim().TrimEnd('\u00B0').TrimEnd();
        return (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out degrees)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out degrees)) && Math.Abs(degrees) <= 360;
    }

    /// <summary>Changes a measurement to what the user typed. Returns why it cannot be, or null.</summary>
    public string? SetDimension(SketchDimension dimension, string text)
    {
        if (text.Trim() == ValueText(dimension)) return null;
        var isAngle = dimension.Kind == DimensionKind.Angle;
        if (isAngle ? !TryParseAngle(text, out var value) : !TryParseLength(text, out value))
            return isAngle ? "Enter an angle, such as 45." : IsMetric ? "Enter a length, such as 19 mm." : "Enter a length, such as 3/4.";
        CommitOptions();
        try
        {
            _session.SetDimension(dimension, value);
            Message = null;
            return null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>Shows a message about something the user did on the drawing.</summary>
    public void Tell(string message) => Message = message;
}
