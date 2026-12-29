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
    private const string TooLarge = "That would make the symbol too large.";

    /// <summary>What the changes of a drag are done to; null when nothing is dragged.</summary>
    private State? _beforeDrag;

    private State Base => _beforeDrag ?? _state;

    /// <summary>Centre of the symbol's box in drawing coordinates. Zero when a symbol is opened.</summary>
    public SketchPoint Origin => _state.Drawing.Origin;

    /// <summary>All lines, arcs, circles and texts, in the order they are drawn.</summary>
    public IReadOnlyList<SketchShape> Shapes => _state.Drawing.Shapes;

    /// <summary>The shape nearest to a point, or null when none is within reach. A text is hit anywhere on it.</summary>
    public int? ShapeAt(double x, double y, double reach)
    {
        var p = new SketchPoint(x, y);
        int? best = null;
        var nearest = reach;
        foreach (var shape in Shapes)
        {
            // A line across a text can still be picked, by pointing right at it.
            var distance = Curve.Of(shape) is { } curve ? curve.DistanceTo(p)
                : RoomOf((SketchText)shape).Contains(p) ? reach / 2 : double.MaxValue;
            if (distance <= nearest) (best, nearest) = (shape.Id, distance);
        }

        return best;
    }

    /// <summary>The shapes inside a rectangle, or with <paramref name="touching"/> also those it crosses.</summary>
    public IReadOnlyList<int> ShapesIn(SketchPoint corner, SketchPoint opposite, bool touching)
    {
        var box = SketchBox.Of(corner, opposite);
        return Shapes.Where(IsIn).Select(s => s.Id).ToList();

        bool IsIn(SketchShape shape)
        {
            var curve = Curve.Of(shape);
            var room = curve?.Box() ?? RoomOf((SketchText)shape);
            if (box.Contains(room)) return true;
            if (!touching || room.Left > box.Right || room.Right < box.Left || room.Top > box.Bottom || room.Bottom < box.Top) return false;
            if (curve is null) return true;
            SketchPoint a = new(box.Left, box.Top), b = new(box.Right, box.Top), c = new(box.Right, box.Bottom), d = new(box.Left, box.Bottom);
            var points = curve.Points();
            return points.Any(p => box.Contains(p)) || points.Zip(points.Skip(1), (p, q) => (p, q)).Any(piece =>
                new[] { (a, b), (b, c), (c, d), (d, a) }.Any(side => Curve.Segments(piece.p, piece.q, side.Item1, side.Item2) is not null));
        }
    }

    /// <summary>About the room a text takes, because Core cannot measure a font.</summary>
    private static SketchBox RoomOf(SketchText text)
    {
        var lines = text.Format.Split('\n');
        double width = lines.Max(l => l.Length) * text.Size * 0.28, height = lines.Length * text.Size * 0.585;
        return new SketchBox(text.At.X - width, text.At.Y - height, text.At.X + width, text.At.Y + height);
    }

    /// <summary>
    /// What a click means. Ends, middles, centres, quadrants and crossings come first, then places that make the line from
    /// <see cref="SnapOptions.From"/> square, touching or at an even angle, then lines, then the grid.
    /// </summary>
    /// <remarks>
    /// At an angle, also one parallel or square to another line, the end of the line falls on a line it meets, else level
    /// with an end or centre, which <see cref="SnapPoint.GuideFrom"/> then is, else on the grid.
    /// </remarks>
    public SnapPoint SnapTo(double x, double y, SnapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return SketchSnap.Find(Base.Drawing, new SketchPoint(x, y), options);
    }

    /// <summary>The arc between two points through a third, to show and to add; null when they are in line. Its id is 0.</summary>
    public static SketchArc? ArcThrough(SketchPoint start, SketchPoint end, SketchPoint through) => SketchEdit.ArcThrough(start, end, through);

    // --- Each returns the id of the new shape. Too short a line or too small a circle throws FormatException.
    public int AddLine(SketchPoint start, SketchPoint end)
    {
        if (!(Curve.Distance(start, end) >= SketchEdit.Smallest)) throw new FormatException("The line is too short.");
        return Add(new SketchLine(0, start, end));
    }

    public int AddArc(SketchPoint start, SketchPoint end, SketchPoint through)
    {
        if (!(Curve.Distance(start, end) >= SketchEdit.Smallest)) throw new FormatException("The arc is too short.");
        return Add(ArcThrough(start, end, through) ?? throw new FormatException("The three points are in line, so there is no arc through them."));
    }

    public int AddCircle(SketchPoint center, double radius)
    {
        if (!(radius >= SketchEdit.Smallest)) throw new FormatException("The circle is too small.");
        return Add(new SketchCircle(0, center, radius));
    }

    public int AddText(SketchPoint at, string format, double size)
    {
        CheckText(format, size);
        return Add(new SketchText(0, at, format, size));
    }

    private int Add(SketchShape shape)
    {
        var id = Base.Drawing.NextId;
        Draw(Base.Drawing.Add(shape));
        return id;
    }

    private static void CheckText(string format, double size)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (string.IsNullOrWhiteSpace(format)) throw new FormatException("The text is empty.");
        if (!(size > 0 && size <= MaxSize)) throw new FormatException("The size of a text must be more than 0.");
    }

    public void EditText(int text, string format, double size)
    {
        CheckText(format, size);
        if (Base.Drawing.Find(text) is not SketchText old) throw new ArgumentException("There is no such text.", nameof(text));
        var next = old with { Format = format, Size = size };
        Draw(next == old ? Base.Drawing : Base.Drawing.Replace(new Dictionary<int, SketchShape> { [text] = next }));
    }

    /// <summary>
    /// Fills the smallest closed loop of lines and arcs around a point, or empties it with <see cref="GlyphFill.None"/>.
    /// The fill follows its lines and goes when one of them is deleted.
    /// </summary>
    /// <remarks>Lines that cross or end on another line close a loop too. It hides nothing that is drawn inside the loop.</remarks>
    /// <exception cref="FormatException">There is no closed loop here, or too many lines cross to look for one.</exception>
    public void Fill(double x, double y, GlyphFill fill) => Draw(Base.Drawing.Fill(new SketchPoint(x, y), fill));

    /// <summary>The fill at a point, to offer another one; null when there is no closed loop here.</summary>
    /// <exception cref="FormatException">Too many lines cross to look for one.</exception>
    public GlyphFill? FillAt(double x, double y) => _state.Drawing.FillAt(new SketchPoint(x, y));

    public void Delete(IReadOnlyList<int> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        Draw(Base.Drawing.Remove(new HashSet<int>(shapes)));
    }

    /// <summary>Moves shapes. Ends of other shapes that meet theirs go along, so corners stay closed.</summary>
    /// <remarks>Does nothing when that would make a line vanish or the symbol too large, because it is called while the mouse moves.</remarks>
    public void Move(IReadOnlyList<int> shapes, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        TryDraw(edit => edit.Move(shapes, dx, dy));
    }

    public IReadOnlyList<SketchGrip> Grips(IReadOnlyList<int> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        return shapes.Distinct().Select(_state.Drawing.Find).Where(s => s is not null).SelectMany(s => GripsOf(s!)).ToList();
    }

    private static IEnumerable<SketchGrip> GripsOf(SketchShape shape)
    {
        if (Curve.Of(shape) is not { } curve)
        {
            yield return new SketchGrip(shape.Id, GripKind.Center, 0, ((SketchText)shape).At);
            yield break;
        }

        if (!curve.IsLine) yield return new SketchGrip(shape.Id, GripKind.Center, 0, curve.Center);
        if (curve.IsClosed)
        {
            foreach (var (index, at) in curve.Quadrants()) yield return new SketchGrip(shape.Id, GripKind.Quadrant, index, at);
            yield break;
        }

        yield return new SketchGrip(shape.Id, GripKind.Start, 0, curve.Start);
        yield return new SketchGrip(shape.Id, GripKind.End, 0, curve.End);
        yield return new SketchGrip(shape.Id, GripKind.Middle, 0, curve.At(0.5));
    }

    /// <summary>Moves one handle to a point: an end takes the ends that meet it along, a middle moves a line and bends an arc.</summary>
    /// <remarks>Does nothing when that would make a line vanish or the symbol too large, because it is called while the mouse moves.</remarks>
    public void MoveGrip(SketchGrip grip, double x, double y)
    {
        var to = new SketchPoint(x, y);
        // From where the handle is now, or was when the drag began; the caller may hold an older one.
        if (Base.Drawing.Find(grip.Shape) is not { } shape
            || !GripsOf(shape).Any(g => g.Kind == grip.Kind && g.Index == grip.Index)) return;
        var at = GripsOf(shape).First(g => g.Kind == grip.Kind && g.Index == grip.Index).At;
        TryDraw(edit =>
        {
            switch (grip.Kind, shape)
            {
                case (GripKind.Start, _):
                    edit.Put(SketchEdit.WithEnds(shape, to, SketchEdit.EndsOf(shape)!.Value.End));
                    break;
                case (GripKind.End, _):
                    edit.Put(SketchEdit.WithEnds(shape, SketchEdit.EndsOf(shape)!.Value.Start, to));
                    break;
                case (GripKind.Middle, SketchArc arc):
                    edit.Put(Bent(arc, to));
                    break;
                case (GripKind.Quadrant, SketchCircle circle):
                    edit.Put(circle with { Radius = Curve.Distance(circle.Center, to) });
                    break;
                default:
                    edit.Move([shape.Id], x - at.X, y - at.Y);
                    break;
            }
        });
    }

    /// <summary>The arc through a point. Across the line between its ends it stays a little round, so that it can come out on the other side.</summary>
    private static SketchArc Bent(SketchArc arc, SketchPoint through)
    {
        double dx = arc.End.X - arc.Start.X, dy = arc.End.Y - arc.Start.Y, chord = Math.Sqrt(dx * dx + dy * dy);
        var off = ((through.X - arc.Start.X) * dy - (through.Y - arc.Start.Y) * dx) / chord;
        var least = Math.Max(0.02 * chord, 0.01);
        if (Math.Abs(off) < least)
        {
            var side = off < 0 ? -least : least;
            through = new SketchPoint((arc.Start.X + arc.End.X) / 2 + dy / chord * side, (arc.Start.Y + arc.End.Y) / 2 - dx / chord * side);
        }

        return ArcThrough(arc.Start, arc.End, through) is { } bent ? bent with { Id = arc.Id } : arc;
    }

    /// <summary>
    /// The measurements to show. Without a selection the width and height of the drawing; for a line its length, angle and
    /// the distances to its nearest neighbours; for an arc or circle its radius and place; for two lines the distance or the
    /// angle between them.
    /// </summary>
    /// <remarks>
    /// An angle is from 0 up to 180. A text has its place. Of two shapes the second one moves. A distance to the edge of the
    /// drawing has no <see cref="SketchDimension.Reference"/>, and leaves out the selected shape when it looks for the edge.
    /// </remarks>
    public IReadOnlyList<SketchDimension> Dimensions(IReadOnlyList<int> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return new SketchDimensions(_state.Drawing, Fixtures(_state.Glyph, _state.Drawing.Origin)).Of(selected);
    }

    /// <summary>Changes the drawing so that a measurement gets another value. A length keeps the start of its line.</summary>
    /// <remarks>
    /// The width and height stretch everything in that direction, so circles become ellipses; with a picture both change
    /// together. An arc that is joined to something keeps its ends when it gets another radius.
    /// </remarks>
    /// <exception cref="FormatException">The value cannot be reached; the message says why.</exception>
    public void SetDimension(SketchDimension dimension, double value)
    {
        ArgumentNullException.ThrowIfNull(dimension);
        var state = Base;
        var measure = new SketchDimensions(state.Drawing, Fixtures(state.Glyph, state.Drawing.Origin));
        if (dimension.Kind is not (DimensionKind.Width or DimensionKind.Height))
        {
            Draw(measure.Set(dimension, value));
            return;
        }

        if (!(value > 0)) throw new FormatException("Type a length greater than 0.");
        if (value > MaxSize) throw new FormatException(TooLarge);
        if (measure.Box is not { } box || (dimension.Kind == DimensionKind.Width ? box.Width : box.Height) is not (> Curve.Near and var old))
            throw new FormatException("Nothing is drawn yet.");
        var scale = value / old;
        if (Math.Abs(scale - 1) < 1e-9) return;
        var isEven = state.Glyph.Images.Count > 0;
        double sx = isEven || dimension.Kind == DimensionKind.Width ? scale : 1, sy = isEven || dimension.Kind == DimensionKind.Height ? scale : 1;
        var next = Stretched(state, state.Glyph.Width * sx, state.Glyph.Height * sy, sx, sy);
        if (next.Drawing.Curves.Any(c => c.Curve.Length < Math.Min(SketchEdit.Smallest, state.Drawing.Curves.Min(o => o.Curve.Length))))
            throw new FormatException("That would make a line too short to see.");
        Change(Fitted(next, next.Drawing));
    }

    /// <remarks>
    /// A line that is joined at one end turns around that end. Lines joined at both ends take their neighbours along. Joining
    /// moves the nearest end; touching moves a loose shape sideways and rounds off or turns one that is joined to the first.
    /// </remarks>
    /// <exception cref="FormatException">The selected shapes do not suit it; the message says what to select.</exception>
    public void Align(AlignKind kind, IReadOnlyList<int> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        Draw(SketchAlign.Apply(Base.Drawing, kind, shapes));
    }

    /// <summary>
    /// Starts a change that is shown while the mouse moves. Until <see cref="EndDrag"/>, each change replaces the one before:
    /// it is done to the drawing as it was here.
    /// </summary>
    /// <remarks>Undo during a drag only ends it, putting everything back.</remarks>
    public void BeginDrag()
    {
        EndDrag(keep: true); // The end of the last one can get lost with the mouse.
        _beforeDrag = _state;
        _naming = false;
    }

    /// <summary>Keeps what the last change made, as one step of undo, or puts everything back.</summary>
    public void EndDrag(bool keep)
    {
        if (_beforeDrag is not { } before) return;
        var last = _state;
        _beforeDrag = null;
        if (last == before) return;
        _state = before;
        if (keep) Change(last);
        else RaiseChanged();
    }

    // ------------------------------------------------------------ the box around the drawing

    private void TryDraw(Action<SketchEdit> change)
    {
        try
        {
            var edit = new SketchEdit(Base.Drawing);
            change(edit);
            Draw(edit.Result());
        }
        catch (FormatException)
        {
            // Stays as it was before this move of the mouse.
        }
    }

    private void Draw(SketchDrawing drawing) =>
        Change(ReferenceEquals(drawing, Base.Drawing) ? Base : Fitted(Base, drawing));

    /// <summary>
    /// The symbol with another drawing, in a box that just holds it. What the drawing does not have, such as connection
    /// points, stays where it is on the paper.
    /// </summary>
    private static State Fitted(State state, SketchDrawing drawing)
    {
        var glyph = state.Glyph;
        var old = state.Drawing.Origin;
        double width = glyph.Width, height = glyph.Height;
        var origin = old;
        var box = new SketchDimensions(drawing, Fixtures(glyph, old)).Box
            ?? SketchBox.Around(drawing.Texts.Select(RoomOf)); // An empty drawing keeps its box.
        if (box is { } b)
        {
            if (!(b.Width <= MaxSize && b.Height <= MaxSize && Math.Abs(b.Left) < 1e6 && Math.Abs(b.Top) < 1e6)) throw new FormatException(TooLarge);
            (width, height) = (Math.Max(1, Math.Round(b.Width, 4)), Math.Max(1, Math.Round(b.Height, 4)));
            origin = new SketchPoint(Short((b.Left + b.Right) / 2), Short((b.Top + b.Bottom) / 2));
        }

        if (!drawing.Texts.All(t => Math.Abs(t.At.X) < 1e6 && Math.Abs(t.At.Y) < 1e6)) throw new FormatException(TooLarge);
        drawing = drawing.WithOrigin(origin);
        double dx = old.X - origin.X, dy = old.Y - origin.Y;
        var next = glyph with
        {
            Width = width, Height = height,
            Paths = drawing.Paths(),
            Texts = TextsOf(drawing),
            Images = glyph.Images.Select(i => new GlyphImage(i.File, Short(i.Width), Short(i.Height), Short(i.X + dx), Short(i.Y + dy), i.Recolor)).ToList(),
            Anchors = glyph.Anchors.ToDictionary(a => a.Key, a => (Short(a.Value.X + dx), Short(a.Value.Y + dy))),
            Outline = glyph.Outline is null || dx == 0 && dy == 0 ? glyph.Outline : PathScale.Apply(glyph.Outline, 1, 1, dx, dy),
        };
        next = next with
        {
            Ports = glyph.Ports.Select(p => Inside(p with { X = OnEdge(Short(p.X + dx), width / 2), Y = OnEdge(Short(p.Y + dy), height / 2) }, next)).ToList(),
        };
        return state with { Glyph = next, Drawing = drawing };

        // A point on the edge of the box stays exactly there, whatever was rounded.
        static double OnEdge(double value, double half) => Math.Abs(half - Math.Abs(value)) < 0.001 ? (value < 0 ? -half : half) : value;
    }

    /// <summary>As many digits as a symbol file keeps.</summary>
    private static double Short(double value) => Math.Round(value, 4) + 0.0;

    private static IReadOnlyList<GlyphText> TextsOf(SketchDrawing drawing) => drawing.Texts
        .Select(t => new GlyphText(t.Format, Short(t.At.X - drawing.Origin.X), Short(t.At.Y - drawing.Origin.Y), t.Size)).ToList();

    /// <summary>Room taken by what is not a line: pictures and connection points, in drawing coordinates.</summary>
    private static List<SketchBox> Fixtures(SymbolGlyph glyph, SketchPoint origin) =>
    [
        .. glyph.Images.Select(i => new SketchBox(
            origin.X + i.X - i.Width / 2, origin.Y + i.Y - i.Height / 2, origin.X + i.X + i.Width / 2, origin.Y + i.Y + i.Height / 2)),
        .. glyph.Ports.Select(p => new SketchBox(origin.X + p.X, origin.Y + p.Y, origin.X + p.X, origin.Y + p.Y)),
    ];

    // --- The symbol of a family

    /// <summary>
    /// Gives the picked family, or its type with <see cref="ThisTypeOnly"/>, this symbol when it is saved, even without a
    /// link to a connector. Does nothing when it has it already.
    /// </summary>
    public void AssignFamily()
    {
        if (Family is not null && !IsAssigned) Change(WithLinkChange(_state, new Assignment(Family, Scope, CurrentLinks())));
    }

    /// <summary>Whether the picked family has this symbol, or will have it once saved.</summary>
    public bool IsAssigned => Family is not null && Same(LinksAfterChanges(_links, out _).Find(Family.Name, Scope)?.Symbol, Name);

    /// <summary>
    /// Writes the link file without the entry of a family or type, which then gets its symbol by the rules again.
    /// Does nothing when there is no entry.
    /// </summary>
    /// <returns>What was removed, for <see cref="RestoreAssignment"/>, or null.</returns>
    /// <remarks>Comments in the file are lost. A session that is open does not notice it before it opens or saves a symbol.</remarks>
    /// <exception cref="FormatException">The link file has a mistake, so writing it would lose something.</exception>
    public static FamilyLink? RemoveAssignment(string folder, string family, string? type)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(family);
        var links = ReadLinks(folder);
        if (links.Families.FirstOrDefault(l => l.IsFor(family, type)) is not { } removed) return null;
        WriteLinks(folder, links.Families.Where(l => !l.IsFor(family, type)));
        return removed;
    }

    /// <summary>Writes back an entry that was removed.</summary>
    /// <exception cref="FormatException">The link file has a mistake, or the family has another symbol by now.</exception>
    public static void RestoreAssignment(string folder, FamilyLink removed)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(removed);
        var links = ReadLinks(folder);
        if (links.Families.FirstOrDefault(l => l.IsFor(removed.Family, removed.Type)) is { } other)
            throw new FormatException($"{removed.Family} has the symbol {other.Symbol} by now.");
        WriteLinks(folder, links.Families.Append(removed));
    }

    private static void WriteLinks(string folder, IEnumerable<FamilyLink> links)
    {
        var files = new FileSet(folder);
        try
        {
            files.Add(FamilyLinks.FileName, path => File.WriteAllText(path, new FamilyLinks(links.ToList()).Write()));
            files.Commit();
        }
        finally
        {
            files.CleanUp();
        }
    }
}
