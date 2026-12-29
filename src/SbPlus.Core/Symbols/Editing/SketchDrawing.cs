using System.Globalization;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// One stretch of the edge of a fill: a shape, or the part of it between two places where others meet or cross it.
/// </summary>
/// <param name="Forward">Whether the edge runs the way the shape does.</param>
internal readonly record struct EdgePiece(int Shape, bool Forward, SketchPoint From, SketchPoint To);

/// <summary>A loop around a fill.</summary>
/// <param name="IsOpen">Whether the last step back to the start is not drawn, as in a file that fills a path without closing it.</param>
internal sealed record Loop(IReadOnlyList<EdgePiece> Pieces, bool IsOpen = false);

/// <summary>
/// The lines and texts of a symbol as shapes, which never change: every edit makes another drawing. It is read from the
/// paths of a symbol and written back to them.
/// </summary>
/// <remarks>
/// All lines have one colour and width, so their order only matters to the fills, which hide what was drawn before. The
/// drawing is therefore a list of parts, one per path: a fill, if any, then lines. A fill always draws its own edge, so
/// it does not matter where a shape it runs along is itself listed.
/// </remarks>
internal sealed class SketchDrawing
{
    /// <summary>What one path of the symbol became.</summary>
    /// <param name="Shapes">Lines that are drawn here, by id.</param>
    /// <param name="Source">The path it was read from, in drawing coordinates, as long as nothing of it changed.</param>
    internal sealed record Part(GlyphFill Fill, IReadOnlyList<Loop> Loops, IReadOnlyList<int> Shapes, GlyphPath? Source = null);

    private readonly Dictionary<int, SketchShape> _lines;

    private SketchDrawing(
        IReadOnlyList<Part> parts, Dictionary<int, SketchShape> lines, IReadOnlyList<SketchText> texts, int nextId, SketchPoint origin)
    {
        _lines = lines;
        (Parts, Texts, NextId, Origin) = (parts, texts, nextId, origin);
        Shapes = [.. parts.SelectMany(p => p.Shapes).Select(id => lines[id]), .. texts];
        Curves = parts.SelectMany(p => p.Shapes).Select(id => (id, Curve.Of(lines[id])!)).ToList();
    }

    public IReadOnlyList<Part> Parts { get; }
    public IReadOnlyList<SketchText> Texts { get; }
    /// <summary>The id the next shape gets.</summary>
    public int NextId { get; }
    /// <summary>Centre of the box of the symbol.</summary>
    public SketchPoint Origin { get; }

    /// <summary>In the order they are drawn; texts are always on top.</summary>
    public IReadOnlyList<SketchShape> Shapes { get; }

    /// <summary>The lines among them.</summary>
    public IReadOnlyList<(int Id, Curve Curve)> Curves { get; }

    public SketchShape? Find(int id) => _lines.TryGetValue(id, out var line) ? line : Texts.FirstOrDefault(t => t.Id == id);

    // ------------------------------------------------------------ reading

    /// <summary>Reads a symbol that is centred on the origin of the drawing.</summary>
    public static SketchDrawing Read(SymbolGlyph glyph)
    {
        var read = new List<(GlyphPath Path, List<Run> Runs)>();
        var next = 1;
        foreach (var path in glyph.Paths)
            read.Add((path, ReadRuns(path, () => next++)));

        var lines = read.SelectMany(r => r.Runs).SelectMany(r => r.Shapes).ToDictionary(s => s.Shape.Id, s => s.Shape);
        var pathOf = read.SelectMany((r, i) => r.Runs.SelectMany(run => run.Shapes).Select(s => (s.Shape.Id, Path: i))).ToDictionary(s => s.Id, s => s.Path);
        var borrowed = read.Where(r => r.Path.Fill != GlyphFill.None).SelectMany(r => Borrowed(r.Runs)).ToList();
        var under = OnOtherLines(lines, pathOf, [.. pathOf.Where(p => read[p.Value].Path.Fill != GlyphFill.None).Select(p => p.Key)],
            [.. borrowed.SelectMany(r => r.Shapes).Select(s => s.Shape.Id)]);
        var parts = new List<Part>();
        foreach (var (path, runs) in read)
        {
            var isFilled = path.Fill != GlyphFill.None;
            var loops = isFilled ? runs.Where(r => !borrowed.Contains(r)).Select(r => LoopOf(r, under, lines)).ToList() : [];
            parts.Add(new Part(loops.Count > 0 ? path.Fill : GlyphFill.None, loops,
                runs.SelectMany(r => r.Shapes).Select(s => s.Shape.Id).Where(id => !under.ContainsKey(id)).ToList(), path));
        }

        foreach (var id in under.Keys) lines.Remove(id);
        var texts = glyph.Texts.Select(t => new SketchText(next++, new SketchPoint(t.X, t.Y), t.Format, t.Size)).ToList();
        return new SketchDrawing(parts, lines, texts, next, default);
    }

    /// <summary>One stroke of a path without lifting the pen.</summary>
    /// <param name="IsOpen">Whether it does not come back to its start.</param>
    private sealed record Run(List<(SketchShape Shape, bool Forward)> Shapes, bool IsOpen);

    /// <summary>
    /// Runs of a filled path that enclose nothing, as <see cref="BorrowedData"/> writes them: a single line, or an arc or
    /// circle there and back.
    /// </summary>
    private static IEnumerable<Run> Borrowed(List<Run> runs)
    {
        for (var i = 0; i < runs.Count; i++)
        {
            if (runs[i].Shapes is not [var (shape, forward)]) continue;
            if (shape is SketchLine) yield return runs[i];
            else if (i + 1 < runs.Count && runs[i + 1].Shapes is [var (back, backForward)] && back.GetType() == shape.GetType()
                && Curve.Of(shape)! is var a && Curve.Of(back)! is var b && a.Covers(b) && b.Covers(a)
                && (a.IsClosed ? forward != backForward : a.Direction(0.5) is var (x, y) && b.Direction(0.5) is var (u, v) && x * u + y * v < 0))
            {
                yield return runs[i];
                yield return runs[++i];
            }
        }
    }

    private static List<Run> ReadRuns(GlyphPath path, Func<int> newId)
    {
        var words = path.Data.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var runs = new List<Run>();
        var shapes = new List<SketchShape>();
        SketchPoint at = default, start = default;
        for (var i = 0; i < words.Length;)
        {
            switch (words[i])
            {
                case "M":
                    Finish();
                    at = start = Point(i + 1);
                    i += 3;
                    break;
                case "L":
                    LineTo(Point(i + 1));
                    i += 3;
                    break;
                case "A":
                    var end = Point(i + 6);
                    double rx = Math.Abs(Number(i + 1)), ry = Math.Abs(Number(i + 2));
                    if (rx < 1e-9 || ry < 1e-9) LineTo(end);
                    else if (Curve.Distance(at, end) > 1e-9)
                    {
                        // Radii too small to span the ends grow, so the drawn ones are kept.
                        var arc = new SketchArc(0, at, end, rx, ry, Number(i + 3), words[i + 4] == "1", words[i + 5] == "1");
                        var curve = Curve.Of(arc)!;
                        if (curve.IsLine) LineTo(end);
                        else shapes.Add(arc with { RadiusX = curve.Radius, RadiusY = curve.RadiusY });
                        at = end;
                    }

                    i += 8;
                    break;
                default: // Z
                    LineTo(start);
                    Finish();
                    i++;
                    break;
            }
        }

        Finish();
        return runs;

        void LineTo(SketchPoint to)
        {
            // Nothing can be seen of a line without a length.
            if (Curve.Distance(at, to) > 1e-3) shapes.Add(new SketchLine(0, at, to));
            at = to;
        }

        void Finish()
        {
            if (shapes.Count == 0) return;
            var isOpen = Curve.Distance(at, start) > Curve.Near;
            runs.Add(!isOpen && WholeCircle(shapes) is { } circle
                ? new Run([(circle.Circle with { Id = newId() }, circle.Forward)], false)
                : new Run(shapes.Select(s => (s with { Id = newId() }, true)).ToList(), isOpen));
            shapes = [];
        }

        SketchPoint Point(int i) => new(Number(i) + path.X, Number(i + 1) + path.Y);
        double Number(int i) => double.Parse(words[i], CultureInfo.InvariantCulture);
    }

    /// <summary>The circle that arcs in a row make together, or null.</summary>
    private static (SketchCircle Circle, bool Forward)? WholeCircle(List<SketchShape> shapes)
    {
        var arcs = shapes.Select(s => s is SketchArc ? Curve.Of(s)! : null).ToList();
        if (arcs[0] is not { IsCircular: true } first || arcs.Any(a => a is not { IsCircular: true }
                || Math.Abs(a.Radius - first.Radius) > 1e-3 || Math.Sign(a.Turn) != Math.Sign(first.Turn))) return null;
        if (Math.Abs(arcs.Sum(a => Math.Abs(a!.Turn)) - 2 * Math.PI) > 1e-2) return null;
        // The centre of a half circle comes out badly when its radius was rounded; the middle between its ends does not.
        var center = arcs.Count == 2 && Math.Abs(Curve.Distance(first.Start, first.End) - 2 * first.Radius) < 1e-3
            ? new SketchPoint((first.Start.X + first.End.X) / 2, (first.Start.Y + first.End.Y) / 2)
            : first.Center;
        // Such as the arcs of a flower, which have one centre each.
        var circle = new SketchCircle(0, center, first.Radius);
        var whole = Curve.Of(circle)!;
        return arcs.All(a => whole.Covers(a!)) ? (circle, first.Turn > 0) : null;
    }

    /// <summary>
    /// Edges of fills that run along another line. A file has to repeat them, as in a valve whose left half is filled again,
    /// but the user sees and moves one line.
    /// </summary>
    /// <remarks>
    /// A longer line that is drawn later is another thing that happens to touch, such as the bar of a check valve.
    /// A line that a fill borrows a part of is therefore written into the path of the fill as well: <see cref="BorrowedData"/>.
    /// </remarks>
    /// <param name="borrowed">Those lines. Each stands for the same line elsewhere.</param>
    /// <returns>The id of the line that stands for each of them.</returns>
    private static Dictionary<int, int> OnOtherLines(Dictionary<int, SketchShape> lines, Dictionary<int, int> pathOf, HashSet<int> edges, HashSet<int> borrowed)
    {
        var curves = lines.ToDictionary(l => l.Key, l => (Curve: Curve.Of(l.Value)!, Box: Curve.Of(l.Value)!.Box()));
        var under = new Dictionary<int, int>();
        foreach (var edge in edges)
        {
            foreach (var (other, (curve, box)) in curves)
            {
                // One that the path itself names is meant, also when rounding moved a huge arc a little.
                var tolerance = borrowed.Contains(other) && pathOf[other] == pathOf[edge] ? 5 * Curve.Near : Curve.Near / 2;
                if (other == edge || !box.Contains(new SketchPoint(curves[edge].Box.Left, curves[edge].Box.Top), 2 * tolerance)
                    || !curve.Covers(curves[edge].Curve, tolerance)) continue;
                if (!curves[edge].Curve.Covers(curve))
                {
                    if (borrowed.Contains(other) ? pathOf[other] != pathOf[edge] : pathOf[other] > pathOf[edge]) continue;
                }
                else if (borrowed.Contains(edge) != borrowed.Contains(other))
                {
                    if (borrowed.Contains(other)) continue;
                }
                // Of two that are the same, the first one stays.
                else if (other > edge && edges.Contains(other)) continue;

                under[edge] = other;
                break;
            }
        }

        foreach (var edge in under.Keys.ToList())
        {
            var seen = new HashSet<int> { edge };
            while (under.TryGetValue(under[edge], out var next) && seen.Add(next)) under[edge] = next;
        }

        // Only possible when lines are the same within tolerance but not all with each other.
        foreach (var edge in under.Where(u => under.ContainsKey(u.Value)).Select(u => u.Key).ToList()) under.Remove(edge);
        return under;
    }

    private static Loop LoopOf(Run run, Dictionary<int, int> under, Dictionary<int, SketchShape> lines)
    {
        var pieces = new List<EdgePiece>();
        foreach (var (shape, isForward) in run.Shapes)
        {
            var curve = Curve.Of(shape)!;
            var (id, forward) = (shape.Id, isForward);
            if (under.TryGetValue(shape.Id, out var other))
            {
                var line = Curve.Of(lines[other])!;
                var (a, b) = (curve.Direction(0.5), line.Direction(line.Nearest(curve.At(0.5))));
                (id, forward) = (other, a.X * b.X + a.Y * b.Y > 0 == isForward);
            }

            pieces.Add(new EdgePiece(id, forward, curve.Start, curve.End));
        }

        return new Loop(Joined(pieces, run.IsOpen), run.IsOpen);
    }

    /// <summary>Pieces in a row along one shape as one piece.</summary>
    internal static List<EdgePiece> Joined(List<EdgePiece> pieces, bool isOpen = false)
    {
        var result = new List<EdgePiece>();
        foreach (var piece in pieces)
        {
            if (result.Count > 0 && result[result.Count - 1] is var last && last.Shape == piece.Shape && last.Forward == piece.Forward)
                result[result.Count - 1] = last with { To = piece.To };
            else result.Add(piece);
        }

        if (!isOpen && result.Count > 1 && result[result.Count - 1] is var end && end.Shape == result[0].Shape && end.Forward == result[0].Forward)
        {
            result[0] = result[0] with { From = end.From };
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    // ------------------------------------------------------------ writing

    /// <summary>The paths of the symbol, centred on <see cref="Origin"/>.</summary>
    public IReadOnlyList<GlyphPath> Paths()
    {
        var paths = new List<GlyphPath>();
        var placeOf = Parts.SelectMany((p, i) => p.Shapes.Select(id => (Id: id, Place: i))).ToDictionary(s => s.Id, s => s.Place);
        for (var i = 0; i < Parts.Count; i++)
        {
            var part = Parts[i];
            if (part.Source is { } source)
            {
                paths.Add(Origin == default
                    ? source
                    : new GlyphPath(PathScale.Apply(source.Data, 1, 1, source.X - Origin.X, source.Y - Origin.Y), source.Fill));
                continue;
            }

            var left = part.Shapes.ToList();
            if (part.Fill != GlyphFill.None && part.Loops.Count > 0)
            {
                var pieces = part.Loops.SelectMany(l => l.Pieces).ToList();
                // A circle that a longer loop goes round on its way is read as arcs.
                var whole = new HashSet<int>(part.Loops.SelectMany(l => l.Pieces.Where(p => IsWhole(p) && (l.Pieces.Count == 1 || _lines[p.Shape] is not SketchCircle)))
                    .Select(p => p.Shape));
                left.RemoveAll(whole.Contains);
                // Only those that are drawn later: they would show through a fill that covers them.
                var borrowed = pieces.Select(p => p.Shape).Distinct().Where(id => !whole.Contains(id) && placeOf[id] >= i);
                paths.Add(new GlyphPath(string.Join(" ", part.Loops.Select(LoopData).Concat(borrowed.Select(BorrowedData))), part.Fill));
            }

            if (left.Count > 0) paths.Add(new GlyphPath(ChainData(left.Select(id => _lines[id]).ToList())));
        }

        return paths;
    }

    private string At(SketchPoint p) => PathScale.Text(p.X - Origin.X) + " " + PathScale.Text(p.Y - Origin.Y);

    private bool IsWhole(EdgePiece piece)
    {
        var curve = Curve.Of(_lines[piece.Shape])!;
        return curve.IsClosed
            ? piece.From == piece.To
            : Close(piece.From, curve.Start) && Close(piece.To, curve.End) || Close(piece.From, curve.End) && Close(piece.To, curve.Start);

        static bool Close(SketchPoint a, SketchPoint b) => Curve.Distance(a, b) <= Curve.Near;
    }

    private string LoopData(Loop loop)
    {
        // A circle that a line touches may have been walked from there; it is written like any other.
        if (loop.Pieces is [{ Shape: var id, Forward: var isForward } whole] && whole.From == whole.To && Curve.Of(_lines[id])! is { IsClosed: true } round)
            loop = loop with { Pieces = [new EdgePiece(id, isForward, round.Start, round.Start)] };
        var data = "M " + At(loop.Pieces[0].From);
        for (var i = 0; i < loop.Pieces.Count; i++)
        {
            var piece = loop.Pieces[i];
            if (_lines[piece.Shape] is SketchLine)
            {
                // Closing the path draws the last line.
                if (loop.IsOpen || i < loop.Pieces.Count - 1) data += " L " + At(piece.To);
                continue;
            }

            var curve = Curve.Of(_lines[piece.Shape])!;
            var (from, to) = Span(curve, piece);
            var turn = curve.Turn * (to - from);
            // An arc cannot say that it goes all the way round. A part of another shape is cut up further where rounding would
            // move it off that shape; reading puts it together again.
            var isAlone = curve.IsClosed ? loop.Pieces.Count == 1 : IsWhole(piece);
            var count = Math.Abs(turn) > 2 * Math.PI - 1e-3 ? isAlone ? 2 : 4 : !isAlone && IsNearHalf(turn) ? 2 : 1;
            for (var k = 1; k <= count; k++)
                data += ArcData(piece.Shape, turn / count, k == 1 ? piece.From : curve.At(from + (to - from) * (k - 1) / count),
                    k == count ? piece.To : curve.At(from + (to - from) * k / count));
        }

        return loop.IsOpen ? data : data + " Z";
    }

    /// <summary>
    /// A line whose part is the edge of a fill, for the path of that fill. Reading knows by it that the two belong together.
    /// It encloses nothing, however fills are counted: an arc goes there and back, each time with the pen lifted before.
    /// </summary>
    private string BorrowedData(int id)
    {
        var curve = Curve.Of(_lines[id])!;
        var there = LoopData(new Loop([new EdgePiece(id, true, curve.Start, curve.End)], IsOpen: true));
        return curve.IsLine ? there : there + " " + LoopData(new Loop([new EdgePiece(id, false, curve.End, curve.Start)], IsOpen: true));
    }

    /// <summary>Whether an arc is so near half a circle that rounding its ends and radius moves its centre a lot.</summary>
    private static bool IsNearHalf(double turn) => Math.Abs(Math.Cos(turn / 2)) < 0.2;

    private string ArcData(int shape, double turn, SketchPoint from, SketchPoint to)
    {
        var (rx, ry, degrees) = _lines[shape] switch
        {
            SketchArc arc => (arc.RadiusX, arc.RadiusY, arc.Rotation),
            SketchCircle circle => (circle.Radius, circle.Radius, 0),
            _ => throw new InvalidOperationException("A line has no radius."),
        };
        var radii = PathScale.Text(rx) + " " + PathScale.Text(ry);
        if (_lines[shape] is SketchArc && rx == ry && IsNearHalf(turn))
        {
            // The radius that keeps the centre with the ends as they are written, in more digits when it needs them.
            double cx = Math.Round(to.X - Origin.X, 4) - Math.Round(from.X - Origin.X, 4), cy = Math.Round(to.Y - Origin.Y, 4) - Math.Round(from.Y - Origin.Y, 4);
            var high = rx * Math.Cos(turn / 2);
            var radius = NumberText.Invariant($"{Math.Round(Math.Sqrt(high * high + (cx * cx + cy * cy) / 4), 8)}");
            radii = radius + " " + radius;
        }

        // From half a circle on, as other programs write it.
        return $" A {radii} {PathScale.Text(degrees)} {(Math.Abs(turn) > Math.PI - 1e-6 ? 1 : 0)} {(turn > 0 ? 1 : 0)} {At(to)}";
    }

    /// <summary>Where a piece starts and ends on its curve. On a circle the end can be up to one round further.</summary>
    private static (double From, double To) Span(Curve curve, EdgePiece piece)
    {
        double from = curve.Nearest(piece.From), to = curve.Nearest(piece.To);
        if (!curve.IsClosed) return (from, to);
        if (piece.Forward && to <= from + 1e-6) to++;
        if (!piece.Forward && to >= from - 1e-6) to--;
        return (from, to);
    }

    /// <summary>Lines as few strokes, each from end to end.</summary>
    private string ChainData(List<SketchShape> shapes)
    {
        var strokes = new List<string>();
        while (shapes.Count > 0)
        {
            var first = shapes[0];
            shapes.RemoveAt(0);
            if (first is SketchCircle circle)
            {
                strokes.Add(LoopData(new Loop([new EdgePiece(circle.Id, true, Curve.Of(circle)!.Start, Curve.Of(circle)!.Start)])));
                continue;
            }

            var pieces = new List<EdgePiece> { Piece(first, true) };
            while (Take(pieces[pieces.Count - 1].To) is { } next) pieces.Add(next);
            while (Take(pieces[0].From) is { } before)
                pieces.Insert(0, before with { Forward = !before.Forward, From = before.To, To = before.From });
            // Two lines on top of each other close nothing.
            var isClosed = pieces.Count > 1 && IsSame(pieces[0].From, pieces[pieces.Count - 1].To);
            strokes.Add(LoopData(new Loop(pieces, !isClosed)));
        }

        return string.Join(" ", strokes);

        EdgePiece? Take(SketchPoint end)
        {
            for (var i = 0; i < shapes.Count; i++)
            {
                if (shapes[i] is SketchCircle) continue;
                // Without a curve, which would be made for every shape and every step.
                var (a, b) = SketchEdit.EndsOf(shapes[i])!.Value;
                if (!IsSame(a, end) && !IsSame(b, end)) continue;
                var piece = Piece(shapes[i], IsSame(a, end));
                shapes.RemoveAt(i);
                return piece;
            }

            return null;
        }

        static EdgePiece Piece(SketchShape shape, bool isForward)
        {
            var curve = Curve.Of(shape)!;
            return isForward ? new(shape.Id, true, curve.Start, curve.End) : new(shape.Id, false, curve.End, curve.Start);
        }

        // Closer than for the user, because the line must not move.
        static bool IsSame(SketchPoint a, SketchPoint b) => Curve.Distance(a, b) < 1e-4;
    }

    /// <summary>One shape as path data in drawing coordinates.</summary>
    public static string DataOf(SketchShape shape)
    {
        var drawing = new SketchDrawing([], new() { [shape.Id] = shape }, [], 0, default);
        return drawing.ChainData([shape]);
    }

    // ------------------------------------------------------------ changes

    private SketchDrawing With(
        IReadOnlyList<Part>? parts = null, Dictionary<int, SketchShape>? lines = null, IReadOnlyList<SketchText>? texts = null, int? nextId = null,
        SketchPoint? origin = null) =>
        new(parts ?? Parts, lines ?? _lines, texts ?? Texts, nextId ?? NextId, origin ?? Origin);

    public SketchDrawing WithOrigin(SketchPoint origin) => origin == Origin ? this : With(origin: origin);

    /// <summary>Adds a shape on top. It gets <see cref="NextId"/>.</summary>
    public SketchDrawing Add(SketchShape shape)
    {
        shape = shape with { Id = NextId };
        if (shape is SketchText text) return With(texts: [.. Texts, text], nextId: NextId + 1);
        var parts = Parts.ToList();
        // Lines drawn one after another go into one path.
        if (parts.Count > 0 && parts[parts.Count - 1] is { Source: null, Fill: GlyphFill.None } last)
            parts[parts.Count - 1] = last with { Shapes = [.. last.Shapes, shape.Id] };
        else parts.Add(new Part(GlyphFill.None, [], [shape.Id]));
        return With(parts, new(_lines) { [shape.Id] = shape }, nextId: NextId + 1);
    }

    public SketchDrawing Remove(IReadOnlyCollection<int> ids)
    {
        var lines = new Dictionary<int, SketchShape>(_lines);
        foreach (var id in ids) lines.Remove(id);
        var texts = Texts.Where(t => !ids.Contains(t.Id)).ToList();
        if (lines.Count == _lines.Count && texts.Count == Texts.Count) return this;

        var parts = new List<Part>();
        foreach (var part in Parts)
        {
            if (!UsedBy(part).Any(ids.Contains))
            {
                parts.Add(part);
                continue;
            }

            var changed = Without(part, l => l.Pieces.Any(p => ids.Contains(p.Shape)), _lines);
            changed = changed with { Shapes = part.Shapes.Where(id => !ids.Contains(id)).ToList() };
            if (changed.Shapes.Count > 0 || changed.Loops.Count > 0) parts.Add(changed);
        }

        return With(parts, lines, texts);
    }

    /// <summary>Puts other shapes in place of those with the same id. Fills follow their edges, and go when these no longer close.</summary>
    public SketchDrawing Replace(IReadOnlyDictionary<int, SketchShape> changed)
    {
        if (changed.Count == 0) return this;
        var lines = new Dictionary<int, SketchShape>(_lines);
        foreach (var (id, shape) in changed)
            if (shape is not SketchText) lines[id] = shape;
        var parts = new List<Part>();
        foreach (var part in Parts)
        {
            if (!UsedBy(part).Any(changed.ContainsKey))
            {
                parts.Add(part);
                continue;
            }

            var followed = part.Loops.ToDictionary(l => l, l => Followed(l, lines));
            var kept = Without(part, l => followed[l] is null, _lines);
            var next = kept with { Loops = kept.Loops.Select(l => followed[l]!).ToList() };
            // A hole that sticks out of its fill would be painted there. It goes, with what was in it.
            var isOut = kept.Loops.Where(l => part.Loops.Any(o => IsInside(l, o, _lines)) && !next.Loops.Any(o => IsInside(followed[l]!, o, lines))).ToList();
            if (isOut.Count > 0)
                next = next with { Loops = kept.Loops.Where(l => !isOut.Any(h => ReferenceEquals(l, h) || IsInside(l, h, _lines))).Select(l => followed[l]!).ToList() };
            parts.Add(next);
        }

        return With(parts, lines, Texts.Select(t => changed.TryGetValue(t.Id, out var text) ? (SketchText)text : t).ToList());
    }

    private static IEnumerable<int> UsedBy(Part part) => part.Shapes.Concat(part.Loops.SelectMany(l => l.Pieces).Select(p => p.Shape));

    /// <summary>
    /// A part without some of its loops. Loops inside them go too: a hole means nothing without the fill around it.
    /// </summary>
    private static Part Without(Part part, Func<Loop, bool> isGone, Dictionary<int, SketchShape> lines)
    {
        var gone = part.Loops.Where(isGone).ToList();
        var around = gone.Select(l => Polygon(l, lines)).ToList();
        var kept = part.Loops.Where(l => !gone.Contains(l) && !around.Any(a => Contains(a, InsideOf(Polygon(l, lines))))).ToList();
        return part with { Loops = kept, Fill = kept.Count == 0 ? GlyphFill.None : part.Fill, Source = null };
    }

    /// <summary>Whether one loop lies in another one, where the two may share edges.</summary>
    private static bool IsInside(Loop loop, Loop other, Dictionary<int, SketchShape> lines)
    {
        if (ReferenceEquals(loop, other)) return false;
        return PointsOf(loop).All(p => IsIn(other, p) || IsAlong(other, p)) && !PointsOf(other).Any(p => IsIn(loop, p) && !IsAlong(loop, p));

        List<SketchPoint> PointsOf(Loop l) => l.Pieces.SelectMany(p => Curve.Of(lines[p.Shape])! is { IsLine: false } curve && Span(curve, p) is var (from, to)
            ? curve.Points(from, to)
            : Enumerable.Range(0, 17).Select(i => new SketchPoint(p.From.X + (p.To.X - p.From.X) * i / 16, p.From.Y + (p.To.Y - p.From.Y) * i / 16))).ToList();
        bool IsIn(Loop l, SketchPoint p) => Contains(Polygon(l, lines), p);
        bool IsAlong(Loop l, SketchPoint p) => l.Pieces.Any(e => Curve.Of(lines[e.Shape])!.DistanceTo(p) <= 2 * Curve.Near);
    }

    /// <summary>The loop along the shapes as they are now, or null when they no longer meet.</summary>
    private Loop? Followed(Loop loop, Dictionary<int, SketchShape> lines)
    {
        var pieces = loop.Pieces;
        var count = pieces.Count;
        var corners = new SketchPoint[count + 1]; // Corner i is where piece i starts.
        for (var i = 0; i <= count; i++)
        {
            if (loop.IsOpen && (i == 0 || i == count))
            {
                var piece = i == 0 ? pieces[0] : pieces[count - 1];
                Curve old = Curve.Of(_lines[piece.Shape])!, now = Curve.Of(lines[piece.Shape])!;
                corners[i] = now.At(old.Nearest(i == 0 ? piece.From : piece.To));
            }
            else if (i == count) corners[i] = corners[0];
            else if (Corner(pieces[(i + count - 1) % count], pieces[i]) is { } corner) corners[i] = corner;
            else return null;
        }

        return loop with { Pieces = pieces.Select((p, i) => p with { From = corners[i], To = corners[i + 1] }).ToList() };

        SketchPoint? Corner(EdgePiece before, EdgePiece after)
        {
            var place = after.From;
            var (a, b) = (lines[before.Shape], lines[after.Shape]);
            if (ReferenceEquals(a, _lines[before.Shape]) && ReferenceEquals(b, _lines[after.Shape])) return place;
            Curve oldA = Curve.Of(_lines[before.Shape])!, oldB = Curve.Of(_lines[after.Shape])!, newA = Curve.Of(a)!, newB = Curve.Of(b)!;
            if (before.Shape == after.Shape) return newA.At(oldA.Nearest(place));
            foreach (var (old, now, other) in new[] { (oldA, newA, newB), (oldB, newB, newA) })
            {
                if (old.IsClosed) continue;
                if (Curve.Distance(old.Start, place) <= Curve.Near && other.Touches(now.Start)) return now.Start;
                if (Curve.Distance(old.End, place) <= Curve.Near && other.Touches(now.End)) return now.End;
            }

            var guess = newA.At(oldA.Nearest(place));
            var meetings = Curve.Meetings(newA, newB);
            return meetings.Count == 0 ? null : meetings.MinBy(p => Curve.Distance(p, guess));
        }
    }

    /// <summary>Scales the drawing around <see cref="Origin"/>. A circle that is stretched becomes two arcs; texts keep their size.</summary>
    public SketchDrawing Stretch(double sx, double sy)
    {
        var next = NextId;
        var lines = new Dictionary<int, SketchShape>();
        var halves = new Dictionary<int, int>();
        foreach (var (id, shape) in _lines)
        {
            switch (shape)
            {
                case SketchLine line:
                    lines[id] = new SketchLine(id, Moved(line.Start), Moved(line.End));
                    break;
                case SketchArc arc:
                    var (rx, ry, degrees) = PathScale.Ellipse(arc.RadiusX, arc.RadiusY, arc.Rotation, sx, sy);
                    lines[id] = arc with { Start = Moved(arc.Start), End = Moved(arc.End), RadiusX = rx, RadiusY = ry, Rotation = degrees };
                    break;
                case SketchCircle circle when sx == sy:
                    lines[id] = new SketchCircle(id, Moved(circle.Center), circle.Radius * sx);
                    break;
                case SketchCircle circle:
                    var curve = Curve.Of(circle)!;
                    SketchPoint left = Moved(curve.Start), right = Moved(curve.At(0.5));
                    lines[id] = new SketchArc(id, left, right, circle.Radius * sx, circle.Radius * sy, 0, true, true);
                    lines[next] = new SketchArc(next, right, left, circle.Radius * sx, circle.Radius * sy, 0, true, true);
                    halves[id] = next++;
                    break;
            }
        }

        var parts = Parts.Select(p => p with
        {
            Shapes = p.Shapes.SelectMany(id => halves.TryGetValue(id, out var half) ? new[] { id, half } : [id]).ToList(),
            Loops = p.Loops.Select(l => l with { Pieces = l.Pieces.SelectMany(Halved).Select(e => e with { From = Moved(e.From), To = Moved(e.To) }).ToList() }).ToList(),
            // The fill now runs along two arcs, which the old text does not know.
            Source = p.Source is not { } s || p.Loops.Any(l => l.Pieces.Any(e => halves.ContainsKey(e.Shape))) ? null : new GlyphPath(
                PathScale.Apply(s.Data, sx, sy, s.X * sx + Origin.X * (1 - sx), s.Y * sy + Origin.Y * (1 - sy)), s.Fill),
        }).ToList();
        return With(parts, lines, Texts.Select(t => t with { At = Moved(t.At) }).ToList(), next);

        SketchPoint Moved(SketchPoint p) => new(Origin.X + (p.X - Origin.X) * sx, Origin.Y + (p.Y - Origin.Y) * sy);

        // Cuts a piece of a circle where its two halves meet.
        IEnumerable<EdgePiece> Halved(EdgePiece piece)
        {
            if (!halves.TryGetValue(piece.Shape, out var half))
            {
                yield return piece;
                yield break;
            }

            var curve = Curve.Of(_lines[piece.Shape])!;
            var (from, to) = Span(curve, piece);
            var step = piece.Forward ? 1 : -1;
            var at = piece.From;
            while (Math.Abs(to - from) > 1e-9)
            {
                var seam = (piece.Forward ? Math.Floor(from * 2 + 1e-9) + 1 : Math.Ceiling(from * 2 - 1e-9) - 1) / 2;
                var isLast = (to - seam) * step <= 1e-9;
                var next = isLast ? to : seam;
                var middle = (from + next) / 2;
                var end = isLast ? piece.To : curve.At(next);
                yield return new EdgePiece(middle - Math.Floor(middle) < 0.5 ? piece.Shape : half, piece.Forward, at, end);
                (from, at) = (next, end);
            }
        }
    }

    // ------------------------------------------------------------ fills

    /// <summary>Place of the topmost fill at a point in <see cref="Parts"/>, or -1.</summary>
    private int PartAt(SketchPoint p)
    {
        for (var i = Parts.Count - 1; i >= 0; i--)
            if (Parts[i].Fill != GlyphFill.None && IsFilled(Parts[i], p)) return i;
        return -1;
    }

    private bool IsFilled(Part part, SketchPoint p) => part.Loops.Count(l => Contains(Polygon(l, _lines), p)) % 2 == 1;

    public GlyphFill? FillAt(SketchPoint p) =>
        PartAt(p) is >= 0 and var part ? Parts[part].Fill : SketchLoops.Around(Curves, p) is null ? null : GlyphFill.None;

    /// <exception cref="FormatException">There is no closed loop here.</exception>
    public SketchDrawing Fill(SketchPoint p, GlyphFill fill)
    {
        var top = PartAt(p);
        var parts = Parts.ToList();
        if (SketchLoops.Around(Curves, p) is not { } loop)
        {
            // A path that is filled without being closed.
            if (top < 0) throw new FormatException("There is no closed loop of lines here to fill.");
            if (parts[top].Fill == fill) return this;
            parts[top] = parts[top] with { Fill = fill, Loops = fill == GlyphFill.None ? [] : parts[top].Loops, Source = null };
            return With(parts);
        }

        if (fill == GlyphFill.None)
        {
            if (top < 0) return this;
            for (var i = 0; i < parts.Count; i++)
                if (parts[i].Fill != GlyphFill.None && IsFilled(parts[i], p)) parts[i] = Emptied(parts[i], loop, p);
            return With(parts);
        }

        if (top >= 0 && parts[top].Fill == fill) return this;
        if (top < 0)
        {
            // Closes a hole that was made in a fill of the same kind.
            for (var i = parts.Count - 1; i >= 0; i--)
            {
                if (parts[i].Fill != fill || parts[i].Loops.FirstOrDefault(l => IsSame(l, loop)) is not { } hole) continue;
                var filled = parts[i] with { Loops = parts[i].Loops.Where(l => !ReferenceEquals(l, hole)).ToList(), Source = null };
                if (!IsFilled(filled, p)) continue;
                parts[i] = filled;
                return With(parts);
            }
        }
        else if (parts[top].Loops.FirstOrDefault(l => IsSame(l, loop)) is { } same)
        {
            if (parts[top].Loops.Count == 1)
            {
                parts[top] = parts[top] with { Fill = fill, Source = null };
                return With(parts);
            }

            // With its holes, as it was.
            var around = Polygon(same, _lines);
            var moved = parts[top].Loops.Where(l => ReferenceEquals(l, same) || Contains(around, InsideOf(Polygon(l, _lines)))).ToList();
            var rest = parts[top].Loops.Where(l => !moved.Contains(l)).ToList();
            parts[top] = parts[top] with { Loops = rest, Fill = rest.Count == 0 ? GlyphFill.None : parts[top].Fill, Source = null };
            parts.Insert(top + 1, new Part(fill, moved, []));
            return With(parts);
        }

        // Right on top of the fill around it, or at the very bottom, so that it hides no line and no other fill.
        var place = top + 1;
        parts.Insert(place, new Part(fill, [loop], []));
        return With(WithOwnLines(parts, place));
    }

    /// <summary>Gives a new fill the lines along its edge, so that they are written once.</summary>
    private List<Part> WithOwnLines(List<Part> parts, int place)
    {
        foreach (var id in parts[place].Loops[0].Pieces.Where(IsWhole).Select(p => p.Shape).Distinct())
        {
            var from = parts.FindIndex(p => p.Shapes.Contains(id));
            if (from < 0 || parts[from].Loops.Any(l => l.Pieces.Any(p => p.Shape == id))) continue;
            // A fill in between could hide the line at its new place.
            var between = parts.Skip(Math.Min(from, place) + 1).Take(Math.Abs(from - place) - 1);
            if (between.Any(p => Covers(p, id))) continue;
            parts[from] = parts[from] with { Shapes = parts[from].Shapes.Where(s => s != id).ToList(), Source = null };
            parts[place] = parts[place] with { Shapes = [.. parts[place].Shapes, id] };
            // Another fill that borrows a part of it may now come before it.
            for (var i = 0; i < parts.Count; i++)
                if (parts[i].Loops.Any(l => l.Pieces.Any(p => p.Shape == id && !IsWhole(p)))) parts[i] = parts[i] with { Source = null };
        }

        parts.RemoveAll(p => p.Shapes.Count == 0 && p.Loops.Count == 0 && p.Source is null);
        return parts;
    }

    /// <summary>Whether the fill of a part would hide some of a line. Along its edge it does not.</summary>
    private bool Covers(Part part, int id)
    {
        if (part.Fill == GlyphFill.None) return false;
        var line = Curve.Of(_lines[id])!;
        var along = part.Loops.SelectMany(l => l.Pieces).Where(p => p.Shape == id).Select(p => Span(line, p))
            .Select(s => (Low: Math.Min(s.From, s.To), High: Math.Max(s.From, s.To))).ToList();
        return Enumerable.Range(0, 40).Select(i => (i + 0.5) / 40)
            .Any(t => !along.Any(a => t >= a.Low && t <= a.High || t + 1 <= a.High || t - 1 >= a.Low) && IsFilled(part, line.At(t)));
    }

    /// <summary>A part whose fill leaves out what is inside a loop.</summary>
    private Part Emptied(Part part, Loop loop, SketchPoint p)
    {
        if (part.Loops.FirstOrDefault(l => IsSame(l, loop)) is { } same)
        {
            var without = Without(part, l => ReferenceEquals(l, same), _lines);
            if (!IsFilled(without, p)) return without;
        }

        // Runs against the fill, because SVG counts direction where the pane counts edges.
        var winding = part.Loops.Sum(l => Winding(Polygon(l, _lines), p));
        if (winding * Math.Sign(Area(Polygon(loop, _lines))) > 0)
            loop = loop with { Pieces = loop.Pieces.Reverse().Select(e => new EdgePiece(e.Shape, !e.Forward, e.To, e.From)).ToList() };
        // What was left out inside it is so already, and leaving it out twice would paint it.
        var around = Polygon(loop, _lines);
        var inside = InsideOf(around);
        var others = part.Loops.Where(l => Polygon(l, _lines) is var other && (!Contains(around, InsideOf(other)) || Contains(other, inside)));
        return part with { Loops = [.. others, loop], Source = null };
    }

    private bool IsSame(Loop a, Loop b)
    {
        List<SketchPoint> p = Polygon(a, _lines), q = Polygon(b, _lines);
        SketchBox one = BoxOf(p), two = BoxOf(q);
        return Math.Abs(Math.Abs(Area(p)) - Math.Abs(Area(q))) < 0.001 * Math.Abs(Area(q)) + 0.01
            && one.Contains(two with { Left = two.Left + Curve.Near, Top = two.Top + Curve.Near, Right = two.Right - Curve.Near, Bottom = two.Bottom - Curve.Near })
            && two.Contains(one with { Left = one.Left + Curve.Near, Top = one.Top + Curve.Near, Right = one.Right - Curve.Near, Bottom = one.Bottom - Curve.Near })
            && Contains(p, InsideOf(q));

        static SketchBox BoxOf(List<SketchPoint> points) => SketchBox.Around(points.Select(s => SketchBox.Of(s, s)))!.Value;
    }

    // ------------------------------------------------------------ polygons

    private static List<SketchPoint> Polygon(Loop loop, Dictionary<int, SketchShape> lines)
    {
        var result = new List<SketchPoint>();
        foreach (var piece in loop.Pieces)
        {
            var curve = Curve.Of(lines[piece.Shape])!;
            if (curve.IsLine)
            {
                result.Add(piece.From);
                result.Add(piece.To);
                continue;
            }

            var (from, to) = Span(curve, piece);
            result.AddRange(curve.Points(from, to));
        }

        return result;
    }

    internal static double Area(List<SketchPoint> polygon)
    {
        double area = 0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            area += a.X * b.Y - b.X * a.Y;
        }

        return area / 2;
    }

    internal static bool Contains(List<SketchPoint> polygon, SketchPoint p) => Winding(polygon, p, isParity: true) != 0;

    /// <summary>How often a polygon goes round a point, or with <paramref name="isParity"/> whether an odd number of edges is on its right.</summary>
    private static int Winding(List<SketchPoint> polygon, SketchPoint p, bool isParity = false)
    {
        var winding = 0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            if (a.Y > p.Y == b.Y > p.Y || p.X >= a.X + (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) continue;
            winding = isParity ? 1 - winding : winding + (b.Y > a.Y ? 1 : -1);
        }

        return winding;
    }

    /// <summary>A point just inside a polygon, beside its longest edge.</summary>
    private static SketchPoint InsideOf(List<SketchPoint> polygon)
    {
        var edges = Enumerable.Range(0, polygon.Count).Select(i => (A: polygon[i], B: polygon[(i + 1) % polygon.Count]))
            .OrderByDescending(e => Curve.Distance(e.A, e.B));
        foreach (var (a, b) in edges)
        {
            var length = Curve.Distance(a, b);
            if (length < 1e-6) break;
            // Not at the middle, where another line may well cross.
            double x = a.X + (b.X - a.X) * 0.47, y = a.Y + (b.Y - a.Y) * 0.47;
            foreach (var side in new[] { 0.02, -0.02 })
            {
                var p = new SketchPoint(x - (b.Y - a.Y) / length * side, y + (b.X - a.X) / length * side);
                if (Contains(polygon, p)) return p;
            }
        }

        return polygon[0];
    }
}
