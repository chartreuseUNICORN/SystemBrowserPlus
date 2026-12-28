namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// The drawing tools. Everything here is in drawing coordinates, which stay put while the drawing grows. A symbol is
/// centred on its box, so <see cref="Glyph"/> and the connection points are in other coordinates: add <see cref="Origin"/>
/// to get to the drawing.
/// </summary>
/// <remarks>
/// The box of the symbol follows the drawing after each change here: it holds all lines, pictures and connection points.
/// Opening and saving a symbol without such a change leaves its box and paths as they are.
/// Each method is one step of undo, except between <see cref="BeginDrag"/> and <see cref="EndDrag"/>.
/// </remarks>
public sealed partial class SymbolSession
{
    /// <summary>Centre of the symbol's box in drawing coordinates. Zero when a symbol is opened.</summary>
    public SketchPoint Origin => throw new NotImplementedException();

    /// <summary>All lines, arcs, circles and texts, in the order they are drawn.</summary>
    public IReadOnlyList<SketchShape> Shapes => throw new NotImplementedException();

    /// <summary>The shape nearest to a point, or null when none is within reach. A text is hit anywhere on it.</summary>
    public int? ShapeAt(double x, double y, double reach) => throw new NotImplementedException();

    /// <summary>The shapes inside a rectangle, or with <paramref name="touching"/> also those it crosses.</summary>
    public IReadOnlyList<int> ShapesIn(SketchPoint corner, SketchPoint opposite, bool touching) => throw new NotImplementedException();

    public SnapPoint SnapTo(double x, double y, SnapOptions options) => throw new NotImplementedException();

    /// <summary>The arc between two points through a third, to show and to add; null when they are in line. Its id is 0.</summary>
    public static SketchArc? ArcThrough(SketchPoint start, SketchPoint end, SketchPoint through) => throw new NotImplementedException();

    // --- Each returns the id of the new shape. Too short a line or too small a circle throws FormatException.
    public int AddLine(SketchPoint start, SketchPoint end) => throw new NotImplementedException();
    public int AddArc(SketchPoint start, SketchPoint end, SketchPoint through) => throw new NotImplementedException();
    public int AddCircle(SketchPoint center, double radius) => throw new NotImplementedException();
    public int AddText(SketchPoint at, string format, double size) => throw new NotImplementedException();

    public void EditText(int text, string format, double size) => throw new NotImplementedException();

    /// <summary>
    /// Fills the smallest closed loop of lines and arcs around a point, or empties it with <see cref="GlyphFill.None"/>.
    /// The fill follows its lines and goes when one of them is deleted.
    /// </summary>
    /// <exception cref="FormatException">There is no closed loop here.</exception>
    public void Fill(double x, double y, GlyphFill fill) => throw new NotImplementedException();

    /// <summary>The fill at a point, to offer another one; null when there is no closed loop here.</summary>
    public GlyphFill? FillAt(double x, double y) => throw new NotImplementedException();

    public void Delete(IReadOnlyList<int> shapes) => throw new NotImplementedException();

    /// <summary>Moves shapes. Ends of other shapes that meet theirs go along, so corners stay closed.</summary>
    public void Move(IReadOnlyList<int> shapes, double dx, double dy) => throw new NotImplementedException();

    public IReadOnlyList<SketchGrip> Grips(IReadOnlyList<int> shapes) => throw new NotImplementedException();

    /// <summary>Moves one handle to a point: an end takes the ends that meet it along, a middle moves a line and bends an arc.</summary>
    public void MoveGrip(SketchGrip grip, double x, double y) => throw new NotImplementedException();

    /// <summary>
    /// The measurements to show. Without a selection the width and height of the drawing; for a line its length, angle and
    /// the distances to its nearest neighbours; for an arc or circle its radius and place; for two lines the distance or the
    /// angle between them.
    /// </summary>
    public IReadOnlyList<SketchDimension> Dimensions(IReadOnlyList<int> selected) => throw new NotImplementedException();

    /// <summary>Changes the drawing so that a measurement gets another value. A length keeps the start of its line.</summary>
    /// <exception cref="FormatException">The value cannot be reached; the message says why.</exception>
    public void SetDimension(SketchDimension dimension, double value) => throw new NotImplementedException();

    /// <exception cref="FormatException">The selected shapes do not suit it; the message says what to select.</exception>
    public void Align(AlignKind kind, IReadOnlyList<int> shapes) => throw new NotImplementedException();

    /// <summary>
    /// Starts a change that is shown while the mouse moves. Until <see cref="EndDrag"/>, each change replaces the one before:
    /// it is done to the drawing as it was here.
    /// </summary>
    public void BeginDrag() => throw new NotImplementedException();

    /// <summary>Keeps what the last change made, as one step of undo, or puts everything back.</summary>
    public void EndDrag(bool keep) => throw new NotImplementedException();

    // --- The symbol of a family

    /// <summary>
    /// Gives the picked family, or its type with <see cref="ThisTypeOnly"/>, this symbol when it is saved, even without a
    /// link to a connector. Does nothing when it has it already.
    /// </summary>
    public void AssignFamily() => throw new NotImplementedException();

    /// <summary>Whether the picked family has this symbol, or will have it once saved.</summary>
    public bool IsAssigned => throw new NotImplementedException();

    /// <summary>
    /// Writes the link file without the entry of a family or type, which then gets its symbol by the rules again.
    /// Does nothing when there is no entry.
    /// </summary>
    /// <exception cref="FormatException">The link file has a mistake, so writing it would lose something.</exception>
    public static void RemoveAssignment(string folder, string family, string? type) => throw new NotImplementedException();
}
