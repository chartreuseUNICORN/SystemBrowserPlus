using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// Riser diagram for plumbing: domestic water, sanitary, vent and fire protection. The vertical axis
/// is the building itself: every component stands above the floor line of its level. On a floor the
/// pipe that goes straight on runs to the right and its branches turn off square, as in the duct
/// drawing (<see cref="RunTree"/>); a branch is itself a straight pipe with branches. A pipe between
/// two floors is a vertical line.
/// <para>
/// Hydronic systems have a drawing of their own, <see cref="RiserDiagram"/>, with other rules.
/// </para>
/// <para>
/// Coordinates are computed from the rules, never searched for, so the result is fully
/// deterministic and independent of node/edge insertion order. The complete rule set is written
/// down in <c>docs/design/plumbing-riser-layout.md</c>; keep the two in step.
/// </para>
/// </summary>
public sealed class PlumbingRiserLayout(PlumbingRiserOptions? options = null) : INodePlacer
{
    /// <summary>Half the room kept for a vertical pipe that passes other components.</summary>
    private const double LineHalf = 4;

    private readonly PlumbingRiserOptions _options = options ?? new PlumbingRiserOptions();

    /// <summary>A placed node with its size.</summary>
    private readonly record struct Box(string NodeId, double X, double Y, double Width, double Height)
    {
        public double Left => X - Width / 2;
        public double Right => X + Width / 2;
        public double Bottom => Y - Height / 2;
        public double Top => Y + Height / 2;
    }

    public Placement Place(SystemGraph graph, IReadOnlyDictionary<string, (double Width, double Height)> sizes)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(sizes);
        if (graph.Nodes.Count == 0) return new Placement([], []);

        var levels = graph.Levels
            .OrderBy(l => l.Elevation)
            .ThenBy(l => l.ElementId)
            .ToList();

        var levelOf = ResolveLevels(graph, levels, BuildAdjacency(graph));
        var piece = PlaceParts(graph, levelOf, sizes);

        // A floor is as high as what stands on it needs, and the line runs below all of that, so it
        // is never mistaken for a pipe.
        var floors = new double[levels.Count];
        var rows = new double[levels.Count];
        var onLevel = piece.Nodes.GroupBy(n => n.Level).ToDictionary(g => g.Key, g => (
            Bottom: g.Min(n => n.Y - sizes[n.Id].Height / 2), Top: g.Max(n => n.Y + sizes[n.Id].Height / 2)));
        double y = 0;
        for (var level = 0; level < levels.Count; level++)
        {
            var (bottom, top) = onLevel.GetValueOrDefault(level);
            floors[level] = y;
            rows[level] = y + _options.MinClearance / 2 - bottom;
            y += Math.Max(_options.LevelGap, top - bottom + _options.MinClearance);
        }

        var boxes = piece.Nodes
            .Select(n => new Box(n.Id, n.X, rows[n.Level] + n.Y, sizes[n.Id].Width, sizes[n.Id].Height))
            .OrderBy(b => b.NodeId, StringComparer.Ordinal)
            .ToList();
        boxes.AddRange(StackUnplaced(graph, sizes, boxes));

        double left = boxes.Min(b => b.Left), right = boxes.Max(b => b.Right);
        return new Placement(
            [.. boxes.Select(b => new PlacedNode(b.NodeId, b.X, b.Y))],
            [.. levels.Select((l, i) => new FloorLine(l.Name, left, right, floors[i]))])
        {
            Leaving = piece.Leaving.GroupBy(l => (l.From, l.To)).ToDictionary(g => g.Key, g => (g.Last().X, g.Last().Y)),
        };
    }

    // ---------------------------------------------------------------- levels

    /// <summary>
    /// The level row every node belongs to, as an index into <paramref name="levels"/>.
    /// <para>
    /// A node states its own level through <see cref="PipeData.LevelElevation"/> (the
    /// extractor's <c>LevelResolver</c> writes it, so it normally matches a level exactly and
    /// the nearest-elevation search is a no-op); a node that carries only
    /// <see cref="PipeData.Level"/> is matched by name. Everything else takes the level
    /// of a levelled neighbour — the <b>lower</b> one when neighbours disagree, because a
    /// fitting between two levels belongs to the branch below it — spreading outwards in waves
    /// so the answer never depends on node order. A node with no levelled neighbour at all is
    /// left out and goes to the stack beside the drawing.
    /// </para>
    /// </summary>
    private static Dictionary<string, int> ResolveLevels(
        SystemGraph graph, List<LevelInfo> levels, Dictionary<string, List<string>> adjacency)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (levels.Count == 0) return result;

        foreach (var node in graph.Nodes)
        {
            if (result.ContainsKey(node.Id)) continue;

            var elevation = PipeData.Number(node.Metadata, PipeData.LevelElevation);
            if (elevation is not null)
            {
                result[node.Id] = NearestLevel(levels, elevation.Value);
                continue;
            }

            var name = PipeData.Text(node.Metadata, PipeData.Level);
            if (name is null) continue;

            int byName = levels.FindIndex(l => string.Equals(l.Name, name, StringComparison.Ordinal));
            if (byName >= 0) result[node.Id] = byName;
        }

        // Wave propagation: every round reads only what the previous round decided, so two
        // nodes that could infer from each other cannot race and the result is order-free.
        var ordered = graph.Nodes
            .OrderBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .ToList();

        while (true)
        {
            List<(string Id, int Level)> wave = [];
            foreach (var node in ordered)
            {
                if (result.ContainsKey(node.Id)) continue;
                if (!adjacency.TryGetValue(node.Id, out var neighbours)) continue;

                int? best = null;
                foreach (var neighbour in neighbours)
                {
                    if (!result.TryGetValue(neighbour, out var level)) continue;
                    best = best is null ? level : Math.Min(best.Value, level);
                }

                if (best is not null) wave.Add((node.Id, best.Value));
            }

            if (wave.Count == 0) break;
            foreach (var (id, level) in wave) result[id] = level;
        }

        return result;
    }

    private static int NearestLevel(List<LevelInfo> levels, double elevation)
    {
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < levels.Count; i++)
        {
            double distance = Math.Abs(levels[i].Elevation - elevation);
            if (distance < bestDistance - 1e-9)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // ---------------------------------------------------------------- placement

    /// <summary>
    /// Part of the drawing, relative to the point it hangs on. On its own floor it is a box. On every
    /// other floor it reaches, through the vertical pipes in it, it takes the width of a column.
    /// </summary>
    private sealed class Piece
    {
        /// <summary>Y is on the node's own floor. The nodes of another pipe along a floor stay on it when this piece moves or turns.</summary>
        public List<(string Id, double X, double Y, int Level, bool Settled)> Nodes { get; } = [];

        /// <summary>The direction, Y up, in which a pipe leaves a node, where that is not towards the node it goes to.</summary>
        public List<(string From, string To, double X, double Y, bool Settled)> Leaving { get; } = [];

        public double Left = double.PositiveInfinity, Right = double.NegativeInfinity;
        public double Bottom = double.PositiveInfinity, Top = double.NegativeInfinity;

        /// <summary>What is taken from top to bottom of a floor, which can be this piece's own floor again.</summary>
        public Dictionary<int, (double Left, double Right)> Columns { get; } = [];

        public void Cover(double left, double right, double bottom, double top)
        {
            Left = Math.Min(Left, left);
            Right = Math.Max(Right, right);
            Bottom = Math.Min(Bottom, bottom);
            Top = Math.Max(Top, top);
        }

        public void CoverColumn(int level, double left, double right)
        {
            if (Columns.TryGetValue(level, out var had)) (left, right) = (Math.Min(left, had.Left), Math.Max(right, had.Right));
            Columns[level] = (left, right);
        }

        /// <summary>Adds another piece, moved, and turned over when a scale is -1.</summary>
        public void Add(Piece other, double x, double y, int scaleX = 1, int scaleY = 1)
        {
            foreach (var n in other.Nodes)
                Nodes.Add(n with { X = x + scaleX * n.X, Y = n.Settled ? n.Y : y + scaleY * n.Y });
            foreach (var l in other.Leaving)
                Leaving.Add(l with { X = scaleX * l.X, Y = l.Settled ? l.Y : scaleY * l.Y });
            if (other.Right >= other.Left)
            {
                double a = x + scaleX * other.Left, b = x + scaleX * other.Right, c = y + scaleY * other.Bottom, d = y + scaleY * other.Top;
                Cover(Math.Min(a, b), Math.Max(a, b), Math.Min(c, d), Math.Max(c, d));
            }

            foreach (var (level, column) in other.Columns)
            {
                double a = x + scaleX * column.Left, b = x + scaleX * column.Right;
                CoverColumn(level, Math.Min(a, b), Math.Max(a, b));
            }
        }
    }

    /// <summary>Everything that has a level, the separate parts of the system beside each other.</summary>
    private Piece PlaceParts(
        SystemGraph graph, Dictionary<string, int> levelOf, IReadOnlyDictionary<string, (double Width, double Height)> sizes)
    {
        var tree = new RunTree(graph with
        {
            RootNodeId = graph.RootNodeId ?? SystemStart.Find(graph),
            Nodes = [.. graph.Nodes.Where(n => levelOf.ContainsKey(n.Id))],
        }, levelOf);

        var all = new Piece();
        foreach (var root in tree.Roots)
        {
            var part = Column(root, -1);
            var x = all.Columns.Count == 0 ? 0 : Push(all, part, -1, double.NegativeInfinity, 1, 3 * _options.BranchGap);
            all.Add(part, x, 0);
        }

        return all;

        bool IsOn(string? id, int level) => id is not null && levelOf[id] == level;

        // What hangs on a vertical pipe at x = 0, with the floor it arrives on given the full width of
        // what stands there. The pipe itself passes the floors in between.
        Piece Column(string first, int from)
        {
            var level = levelOf[first];
            var floor = Along(first, level, -sizes[first].Width / 2, arrives: true);
            var column = new Piece();
            foreach (var n in floor.Nodes) column.Nodes.Add(n with { Settled = true });
            foreach (var l in floor.Leaving) column.Leaving.Add(l with { Settled = true });
            foreach (var (other, taken) in floor.Columns) column.CoverColumn(other, taken.Left, taken.Right);
            column.CoverColumn(level, floor.Left, floor.Right);
            for (var between = Math.Min(from, level) + 1; from >= 0 && between < Math.Max(from, level); between++)
                column.CoverColumn(between, -LineHalf, LineHalf);
            return column;
        }

        // How far to go in a direction until a piece is clear of what is placed. Boxes on the floor
        // itself are kept apart by the caller, who knows which of them are above and below each other.
        double Push(Piece placed, Piece piece, int level, double x, int direction, double gap)
        {
            foreach (var (other, column) in piece.Columns)
            {
                if (placed.Columns.TryGetValue(other, out var taken)) Clear(taken, column);
                if (other == level && placed.Right >= placed.Left) Clear((placed.Left, placed.Right), column);
            }

            if (piece.Right >= piece.Left && placed.Columns.TryGetValue(level, out var here)) Clear(here, (piece.Left, piece.Right));
            return double.IsInfinity(x) ? 0 : x;

            void Clear((double Left, double Right) taken, (double Left, double Right) column)
            {
                if (x + column.Left >= taken.Right + gap - 1e-9 || x + column.Right <= taken.Left - gap + 1e-9)
                {
                    // Clear on the near side is not enough: the pieces in between may be in the way.
                    if (direction > 0 ? x + column.Left >= taken.Right : x + column.Right <= taken.Left) return;
                }

                x = direction > 0 ? Math.Max(x, taken.Right + gap - column.Left) : Math.Min(x, taken.Left - gap - column.Right);
            }
        }

        // A straight pipe to the right along a floor, with everything on it. Its row is y = 0 and
        // nothing on this floor comes left of start, except what turns off to the left where it arrives.
        Piece Along(string first, int level, double start, bool arrives)
        {
            var run = new List<string> { first };
            for (var next = Next(first, arrives); next is not null; next = Next(next, false)) run.Add(next);

            // A riser goes on up or down; the pipe along the floor is then its largest branch. So it is
            // where the model does not say, because pipes turn up and down at tees more than at elbows.
            string? Next(string id, bool isRiser) => IsOn(tree.Straight(id), level) ? tree.Straight(id)
                : isRiser || tree.IsGuess(id) ? tree.Children(id).Where(c => IsOn(c, level)).OrderByDescending(tree.Size).FirstOrDefault()
                : null;

            var result = new Piece();
            var clear = run.Max(id => sizes[id].Height) / 2 + _options.BranchGap;
            double above = start - _options.BranchGap, below = above, end = 0;
            for (var i = 0; i < run.Count; i++)
            {
                var id = run[i];
                var (width, height) = sizes[id];
                var isEntry = i == 0 && arrives;
                var x = i == 0 ? start + width / 2 : end + _options.RunGap + width / 2;
                if (i > 0 && result.Columns.TryGetValue(level, out var full)) x = Math.Max(x, full.Right + _options.BranchGap + width / 2);

                var up = new List<Piece>();
                var down = new List<Piece>();
                var later = new List<(Piece Piece, bool Up)>();
                Piece? toLeft = null;
                foreach (var child in tree.Children(id).OrderBy(c => IsOn(c, level)).ThenByDescending(tree.Size))
                {
                    if (i + 1 < run.Count && child == run[i + 1]) continue;

                    if (!IsOn(child, level))
                    {
                        var isUp = levelOf[child] > level;
                        var riser = Riser(id, child, level);
                        // The pipe itself turns up or down here: it does so past the component.
                        if (!isEntry && child == tree.Straight(id) && !tree.IsGuess(id))
                        {
                            riser.Leaving.Add((id, child, 1, 0, false));
                            later.Add((riser, isUp));
                        }
                        else TakeOr(isUp ? up : down, riser, isUp);
                        continue;
                    }

                    if (isEntry && i + 1 < run.Count && toLeft is null && tree.Arrives(id))
                    {
                        toLeft = Along(child, level, width / 2 + _options.RunGap, arrives: false);
                        continue;
                    }

                    var isAbove = up.Count == 0 || down.Count > 0;
                    TakeOr(isAbove ? up : down, Across(child, level, clear, isAbove ? 1 : -1), isAbove);
                }

                void TakeOr(List<Piece> side, Piece piece, bool isUp)
                {
                    var opposite = side == up ? down : up;
                    var together = new Piece();
                    foreach (var other in opposite) together.Add(other, 0, 0);
                    if (side.Count == 0 && !piece.Columns.ContainsKey(level) && !SharesColumn(together, piece)) side.Add(piece);
                    else later.Add((piece, isUp));
                }

                // What hangs on the component moves it along until there is room above and below.
                for (var moved = true; moved;)
                {
                    var was = x;
                    foreach (var piece in up) x = Math.Max(Push(result, piece, level, x, 1, _options.BranchGap), above + _options.BranchGap - piece.Left);
                    foreach (var piece in down) x = Math.Max(Push(result, piece, level, x, 1, _options.BranchGap), below + _options.BranchGap - piece.Left);
                    moved = i > 0 && x > was + 1e-9;
                    if (i == 0 && arrives) x = 0;
                }

                result.Nodes.Add((id, x, 0, level, false));
                foreach (var piece in up) (above, _) = (x + piece.Right, Put(piece, x, true));
                foreach (var piece in down) (below, _) = (x + piece.Right, Put(piece, x, false));
                result.Cover(x - width / 2, x + width / 2, -height / 2, height / 2);
                end = x + width / 2;

                if (toLeft is not null)
                {
                    var mirrored = new Piece();
                    mirrored.Add(toLeft, 0, 0, -1);
                    // Beside everything that hangs on this component, which can reach over the pipe to the left.
                    var free = up.Concat(down).Select(p => x + p.Left - _options.BranchGap).Append(x - width / 2 - _options.RunGap).Min();
                    result.Add(mirrored, Push(result, mirrored, level, Math.Min(x, free - mirrored.Right), -1, _options.BranchGap), 0);
                }

                // No connection point is left for these, so their lines bend.
                foreach (var (piece, isUp) in later)
                {
                    var at = Math.Max(end + _options.RunGap / 2 + LineHalf, (isUp ? above : below) + _options.BranchGap - piece.Left);
                    at = Push(result, piece, level, at, 1, _options.BranchGap);
                    Put(piece, at, isUp);
                    if (isUp) above = at + piece.Right;
                    else below = at + piece.Right;
                }
            }

            return result;

            bool Put(Piece piece, double x, bool isUp)
            {
                result.Add(piece, x, 0, 1, isUp ? 1 : -1);
                return isUp;
            }
        }

        // A straight pipe up from a floor's own pipe, away from it (down when direction is -1; the
        // caller turns it over). Branches go to the left and right.
        Piece Across(string first, int level, double start, int direction)
        {
            var run = new List<string>();
            for (var next = first; IsOn(next, level); next = tree.Straight(next)!) run.Add(next);

            var result = new Piece();
            // A pipe that goes on to another floor stays in line, so everything beside it makes room there.
            var onward = tree.Straight(run[^1]) is { } last && Math.Sign(levelOf[last] - level) == direction ? last : null;
            if (onward is not null)
            {
                var riser = Riser(run[^1], onward, level);
                // What comes back down to this floor cannot stand in line with the pipe.
                if (riser.Columns.ContainsKey(level)) onward = null;
                else result.Add(riser, 0, 0);
            }

            var clear = run.Max(id => sizes[id].Width) / 2 + _options.BranchGap;
            double toLeft = start - _options.BranchGap, toRight = toLeft, end = 0;
            for (var i = 0; i < run.Count; i++)
            {
                var id = run[i];
                var (width, height) = sizes[id];
                var y = i == 0 ? start + height / 2 : end + _options.RunGap + height / 2;

                var sides = new List<(Piece Piece, bool Left, bool First)>();
                foreach (var child in tree.Children(id).OrderByDescending(tree.Size))
                {
                    if (child == onward || i + 1 < run.Count && child == run[i + 1]) continue;
                    Piece piece;
                    if (IsOn(child, level))
                    {
                        piece = Along(child, level, clear, arrives: false);
                    }
                    else
                    {
                        // Beside the pipe, and up or down from there.
                        var turned = new Piece();
                        turned.Leaving.Add((id, child, 1, 0, false));
                        piece = Riser(id, child, level);
                        turned.Add(piece, clear - Math.Min(piece.Left, piece.Columns.Values.Min(c => c.Left)), 0);
                        piece = turned;
                    }

                    bool usedLeft = sides.Any(s => s.Left), usedRight = sides.Any(s => !s.Left);
                    var isLeft = usedRight && !usedLeft || usedLeft == usedRight && toLeft < toRight;
                    var isFirst = isLeft ? !usedLeft : !usedRight;
                    sides.Add((piece, isLeft, isFirst));
                    if (isFirst) y = Math.Max(y, (isLeft ? toLeft : toRight) + _options.BranchGap - Low(piece));
                }

                result.Nodes.Add((id, 0, y, level, false));
                result.Cover(-width / 2, width / 2, y - height / 2, y + height / 2);
                end = y + height / 2;

                foreach (var (piece, isLeft, isFirst) in sides)
                {
                    var at = isFirst ? y : Math.Max(y, (isLeft ? toLeft : toRight) + _options.BranchGap - Low(piece));
                    var placed = new Piece();
                    placed.Add(piece, 0, 0, isLeft ? -1 : 1, direction);
                    result.Add(placed, Push(result, placed, level, 0, isLeft ? -1 : 1, _options.BranchGap), at);
                    var high = at + (double.IsInfinity(placed.Top) ? LineHalf : placed.Top);
                    if (isLeft) toLeft = high;
                    else toRight = high;
                }

                // Turned over with the rest when the pipe runs down, so that its own branches do not.
                double Low(Piece piece) => double.IsInfinity(piece.Bottom) ? -LineHalf : direction > 0 ? piece.Bottom : -piece.Top;
            }

            return result;
        }

        // A pipe to another floor, with everything on it. On this floor it is only a line.
        Piece Riser(string parent, string child, int level)
        {
            var riser = Column(child, level);
            // Straight into the component there, also when the pipe turns before it gets under it.
            riser.Leaving.Add((child, parent, 0, Math.Sign(level - levelOf[child]), true));
            riser.Cover(-LineHalf, LineHalf, 0, 0);
            return riser;
        }

        static bool SharesColumn(Piece a, Piece b) => b.Columns.Any(c =>
            a.Columns.TryGetValue(c.Key, out var had) && c.Value.Left < had.Right && c.Value.Right > had.Left);
    }

    // ---------------------------------------------------------------- graph helpers

    private static Dictionary<string, List<string>> BuildAdjacency(SystemGraph graph)
    {
        var sets = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            sets.TryAdd(node.Id, new SortedSet<string>(StringComparer.Ordinal));

        foreach (var edge in graph.Edges)
        {
            if (!sets.ContainsKey(edge.SourceId) || !sets.ContainsKey(edge.TargetId)) continue;
            if (string.Equals(edge.SourceId, edge.TargetId, StringComparison.Ordinal)) continue;

            sets[edge.SourceId].Add(edge.TargetId);
            sets[edge.TargetId].Add(edge.SourceId);
        }

        return sets.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal);
    }

    // ---------------------------------------------------------------- the rest

    /// <summary>
    /// The nodes no level could be established for, in a vertical stack right of the drawing and
    /// centred on it. Nothing is ever dropped, and the stack reads as "not on the level grid".
    /// </summary>
    private List<Box> StackUnplaced(
        SystemGraph graph, IReadOnlyDictionary<string, (double Width, double Height)> sizes, List<Box> drawing)
    {
        var known = drawing.Select(b => b.NodeId).ToHashSet(StringComparer.Ordinal);
        var unplaced = graph.Nodes.Where(n => !known.Contains(n.Id))
            .OrderBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .ToList();
        if (unplaced.Count == 0) return [];

        double left = drawing.Count == 0 ? 0 : drawing.Max(b => b.Right) + 3 * _options.RunGap;
        double middle = drawing.Count == 0 ? 0 : (drawing.Min(b => b.Bottom) + drawing.Max(b => b.Top)) / 2;
        double height = unplaced.Sum(n => sizes[n.Id].Height) + (unplaced.Count - 1) * _options.MinClearance;

        var stack = new List<Box>(unplaced.Count);
        double top = middle + height / 2;
        foreach (var node in unplaced)
        {
            var (w, h) = sizes[node.Id];
            stack.Add(new Box(node.Id, left + w / 2, top - h / 2, w, h));
            top -= h + _options.MinClearance;
        }

        return stack;
    }
}
