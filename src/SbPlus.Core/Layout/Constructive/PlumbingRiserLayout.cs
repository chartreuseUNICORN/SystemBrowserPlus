using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// Riser diagram for plumbing: domestic water, sanitary, vent and fire protection. The vertical
/// axis is the building itself: a node sits on the row of the level its element belongs to,
/// risers are vertical columns of nodes stacked through those rows, and everything else hangs off
/// a riser as a horizontal branch on its own level, fixtures ending up furthest from the stack
/// because they are furthest along the run.
/// <para>
/// Hydronic systems have a drawing of their own, <see cref="RiserDiagram"/>, with other rules.
/// </para>
/// <para>
/// Coordinates are computed from the rules, never searched for, so the result is fully
/// deterministic and independent of node/edge insertion order. The complete rule set is written
/// down in <c>docs/design/plumbing-riser-layout.md</c>; keep the two in step.
/// </para>
/// <para>
/// Y points up: the lowest level in <see cref="SystemGraph.Levels"/> has its row at y = 0 and each
/// level above it is one uniform row step higher.
/// </para>
/// </summary>
public sealed class PlumbingRiserLayout(PlumbingRiserOptions? options = null) : INodePlacer
{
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

        var adjacency = BuildAdjacency(graph);
        var levelOf = ResolveLevels(graph, levels, adjacency);

        double tallest = sizes.Values.Max(s => s.Height);
        double rowStep = Math.Max(_options.LevelGap, tallest + _options.MinClearance);

        var boxes = PlaceOnLevels(graph, levelOf, adjacency, sizes, rowStep);
        boxes.AddRange(StackUnplaced(graph, sizes, boxes));

        // Components stand above their floor line, so it is never mistaken for a pipe along the row.
        double floorDrop = (tallest + _options.MinClearance) / 2;
        double left = boxes.Min(b => b.Left), right = boxes.Max(b => b.Right);
        return new Placement(
            [.. boxes.Select(b => new PlacedNode(b.NodeId, b.X, b.Y))],
            [.. levels.Select((l, i) => new FloorLine(l.Name, left, right, i * rowStep - floorDrop))]);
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

    /// <summary>One node that is not a column anchor, and where its rules want it drawn.</summary>
    private readonly record struct Occupant(
        string NodeId,
        int LevelIndex,
        int GapIndex,
        int Tier,
        double Rank,
        double Offset,
        double Fraction,
        long ElementId)
    {
        /// <summary>True for a node placed proportionally between two riser columns.</summary>
        public bool IsBetween => Tier == 2;
    }

    /// <summary>
    /// Turns the level rows and the riser columns into coordinates. See the design note for the
    /// rules; the mechanics are: every node lands either on a column (a riser stack's x, or the
    /// seed of a level island that touches no riser) or in the <b>gap</b> between two adjacent
    /// columns; gaps are then made wide enough for the busiest level's occupants; and each
    /// gap's occupants are finally swept left to right at no less than one step apart. Because
    /// a gap is sized for its own occupant count and every desired position is clamped inside
    /// it, a node can never be pushed onto the next column: no two boxes on a level overlap.
    /// </summary>
    private List<Box> PlaceOnLevels(
        SystemGraph graph, Dictionary<string, int> levelOf,
        Dictionary<string, List<string>> adjacency,
        IReadOnlyDictionary<string, (double Width, double Height)> sizes, double rowStep)
    {
        var placements = new List<Box>(graph.Nodes.Count);
        if (levelOf.Count == 0) return placements;

        var nodesById = new Dictionary<string, SysNode>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes) nodesById.TryAdd(node.Id, node);

        var discovery = DiscoveryOrder(graph, adjacency, levelOf, nodesById);
        var stackOf = BuildStacks(graph, levelOf, discovery, out int columnCount);

        // columnOf: every node that owns a column x outright — a riser stack member, or the
        // seed of a level island with no riser in it.
        var columnOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var occupants = new List<Occupant>();

        // Which stack nodes a riser edge reaches from above and from below, so a stack that has
        // several nodes on one level still draws a straight vertical line through them.
        var (up, down) = RiserDegrees(graph, levelOf);

        var byLevel = levelOf
            .GroupBy(kv => kv.Value)
            .ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToList());

        // One anchor per (level, stack), decided before any component is walked: a stack can
        // reach a level through two branch runs that never meet on it, and both halves must
        // still share the one column x rather than each claiming it.
        var extrasSpan = new Dictionary<(int Level, int Stack), double>();
        foreach (var levelIndex in byLevel.Keys.OrderBy(k => k))
        {
            foreach (var group in byLevel[levelIndex]
                .Where(stackOf.ContainsKey)
                .GroupBy(id => stackOf[id])
                .OrderBy(g => g.Key))
            {
                var ordered = group
                    .OrderBy(id => nodesById[id].ElementId)
                    .ThenBy(id => id, StringComparer.Ordinal)
                    .ToList();

                // The continuity node — riser above AND below — holds the column, so the stack
                // is a straight line and the tees beside it stand off to the right.
                var anchor = ordered.FirstOrDefault(id => up.Contains(id) && down.Contains(id))
                    ?? ordered[0];

                columnOf[anchor] = group.Key;

                int i = 0;
                foreach (var id in ordered)
                {
                    if (string.Equals(id, anchor, StringComparison.Ordinal)) continue;

                    i++;
                    occupants.Add(new Occupant(
                        id, levelIndex, group.Key, Tier: 0, Rank: i,
                        Offset: i * _options.InlineSpacing, Fraction: 0,
                        nodesById[id].ElementId));
                }

                extrasSpan[(levelIndex, group.Key)] = i * _options.InlineSpacing;
            }
        }

        foreach (var levelIndex in byLevel.Keys.OrderBy(k => k))
        {
            var members = new HashSet<string>(byLevel[levelIndex], StringComparer.Ordinal);
            List<string> SameLevel(string id) => [.. adjacency[id].Where(members.Contains)];

            foreach (var component in Components(byLevel[levelIndex], SameLevel, discovery))
            {
                var stacks = component
                    .Where(stackOf.ContainsKey)
                    .GroupBy(id => stackOf[id])
                    .OrderBy(g => g.Key)
                    .ToList();

                if (stacks.Count == 0)
                {
                    // A level island with no riser in it: it still gets a column of its own, to
                    // the right of every riser, so it is drawn and reads as separate.
                    int column = columnCount++;
                    var seed = component
                        .OrderByDescending(id => adjacency[id].Count)
                        .ThenBy(id => nodesById[id].ElementId)
                        .ThenBy(id => id, StringComparer.Ordinal)
                        .First();

                    columnOf[seed] = column;
                    AddChain(
                        component.Where(id => !string.Equals(id, seed, StringComparison.Ordinal)),
                        Hops([seed], SameLevel), column, levelIndex, baseOffset: 0);
                    continue;
                }

                var loose = component.Where(id => !stackOf.ContainsKey(id)).ToList();
                if (loose.Count == 0) continue;

                if (stacks.Count == 1)
                {
                    int column = stacks[0].Key;
                    AddChain(loose, Hops(stacks[0], SameLevel), column, levelIndex,
                        baseOffset: extrasSpan[(levelIndex, column)]);
                    continue;
                }

                // Two or more risers joined on this level. A node is drawn BETWEEN two of them
                // only when it is actually on the run from one to the other — d(A,n) + d(n,B)
                // is the whole distance d(A,B) — and hangs off its nearest riser otherwise, so
                // a fixture on a branch past the second riser is not dragged back between them.
                var hops = stacks.ToDictionary(g => g.Key, g => Hops(g, SameLevel));
                var reach = new Dictionary<(int A, int B), int>();
                foreach (var a in stacks)
                {
                    foreach (var b in stacks)
                    {
                        if (a.Key == b.Key) continue;

                        var distance = b
                            .Where(id => hops[a.Key].ContainsKey(id))
                            .Select(id => hops[a.Key][id])
                            .DefaultIfEmpty(int.MaxValue)
                            .Min();

                        reach[(a.Key, b.Key)] = distance;
                    }
                }

                // (Id, Left, Right, T, DLeft); Left == Right means "an ordinary branch off that
                // riser", and T is then unused.
                var between = new List<(string Id, int Left, int Right, double T, int DLeft)>();

                foreach (var id in loose)
                {
                    var reachable = hops
                        .Where(kv => kv.Value.ContainsKey(id))
                        .Select(kv => (Column: kv.Key, Hop: kv.Value[id]))
                        .OrderBy(t => t.Hop)
                        .ThenBy(t => t.Column)
                        .ToList();

                    if (reachable.Count == 0) continue;

                    var first = reachable[0];
                    var second = reachable
                        .Skip(1)
                        .Where(t => reach.TryGetValue((first.Column, t.Column), out var d)
                            && d != int.MaxValue
                            && first.Hop + t.Hop == d)
                        .Select(t => (int?)t.Column)
                        .FirstOrDefault();

                    if (second is null)
                    {
                        between.Add((id, first.Column, first.Column, 0, first.Hop));
                        continue;
                    }

                    int other = hops[second.Value][id];
                    int left = Math.Min(first.Column, second.Value);
                    int right = Math.Max(first.Column, second.Value);
                    int dLeft = left == first.Column ? first.Hop : other;
                    int dRight = right == first.Column ? first.Hop : other;

                    between.Add((id, left, right, (double)dLeft / (dLeft + dRight), dLeft));
                }

                foreach (var group in between
                    .Where(b => b.Left == b.Right)
                    .GroupBy(b => b.Left)
                    .OrderBy(g => g.Key))
                {
                    AddChain(
                        group.Select(b => b.Id),
                        group.ToDictionary(b => b.Id, b => b.DLeft, StringComparer.Ordinal),
                        group.Key, levelIndex, baseOffset: extrasSpan[(levelIndex, group.Key)]);
                }

                foreach (var group in between
                    .Where(b => b.Left != b.Right)
                    .GroupBy(b => (b.Left, b.Right))
                    .OrderBy(g => g.Key.Left).ThenBy(g => g.Key.Right))
                {
                    var ordered = group
                        .OrderBy(b => b.T)
                        .ThenBy(b => b.DLeft)
                        .ThenBy(b => nodesById[b.Id].ElementId)
                        .ThenBy(b => b.Id, StringComparer.Ordinal)
                        .ToList();

                    int span = group.Key.Right - group.Key.Left;
                    for (int j = 0; j < ordered.Count; j++)
                    {
                        // Evenly spaced across the whole span, then expressed as "which gap, and
                        // how far into it", so a gap can be sized before any x is known.
                        double scaled = (j + 1.0) / (ordered.Count + 1) * span;
                        int gap = group.Key.Left + Math.Min((int)Math.Floor(scaled), span - 1);

                        occupants.Add(new Occupant(
                            ordered[j].Id, levelIndex, gap, Tier: 2, Rank: scaled, Offset: 0,
                            Fraction: scaled - (gap - group.Key.Left),
                            nodesById[ordered[j].Id].ElementId));
                    }
                }
            }
        }

        // Gap widths: wide enough for the occupants of the level that needs most.
        // Each takes the room of its own box, so one long label widens its own slot and no other.
        double Slot(double boxWidth) => Math.Max(_options.BranchSpacing, boxWidth + _options.MinClearance);

        var columnSlot = Enumerable.Repeat(Slot(0), Math.Max(columnCount, 1)).ToArray();
        foreach (var (nodeId, column) in columnOf)
            columnSlot[column] = Math.Max(columnSlot[column], Slot(sizes[nodeId].Width));

        var x = new double[Math.Max(columnCount, 1)];
        var busiest = new double[Math.Max(columnCount, 1)];
        foreach (var group in occupants.GroupBy(o => (o.GapIndex, o.LevelIndex)))
            busiest[group.Key.GapIndex] = Math.Max(busiest[group.Key.GapIndex], group.Sum(o => Slot(sizes[o.NodeId].Width)));

        for (int c = 1; c < columnCount; c++)
            x[c] = x[c - 1] + Math.Max(_options.RiserSpacing, busiest[c - 1] + (columnSlot[c - 1] + columnSlot[c]) / 2);

        foreach (var (nodeId, column) in columnOf)
            placements.Add(BoxAt(nodeId, x[column], levelOf[nodeId] * rowStep));

        foreach (var group in occupants
            .GroupBy(o => (o.GapIndex, o.LevelIndex))
            .OrderBy(g => g.Key.GapIndex).ThenBy(g => g.Key.LevelIndex))
        {
            int gap = group.Key.GapIndex;
            double left = x[gap];
            bool last = gap >= columnCount - 1;
            double width = last ? 0 : x[gap + 1] - left;

            // Left to right by where the rules want each node, with the tier breaking a tie:
            // a branch node's wish is its hop distance out from the riser, a between node's is
            // how far along the run from one riser to the next it sits.
            var ordered = group
                .Select(o => (Occupant: o, Desired: left + (o.IsBetween ? o.Fraction * width : o.Offset)))
                .OrderBy(t => t.Desired)
                .ThenBy(t => t.Occupant.Tier)
                .ThenBy(t => t.Occupant.Rank)
                .ThenBy(t => t.Occupant.ElementId)
                .ThenBy(t => t.Occupant.NodeId, StringComparer.Ordinal)
                .ToList();

            // Each box may reach at most far enough that those still to come fit before the next
            // column: with the gap sized for the level that needs most, nothing is pushed onto it.
            double cursor = left, before = columnSlot[gap];
            double toCome = ordered.Sum(t => Slot(sizes[t.Occupant.NodeId].Width));
            foreach (var (occupant, desired) in ordered)
            {
                double slot = Slot(sizes[occupant.NodeId].Width);
                double ceiling = last ? double.MaxValue : x[gap + 1] - columnSlot[gap + 1] / 2 - toCome + slot / 2;
                cursor = Math.Min(Math.Max(cursor + (before + slot) / 2, desired), ceiling);
                placements.Add(BoxAt(occupant.NodeId, cursor, occupant.LevelIndex * rowStep));
                toCome -= slot;
                before = slot;
            }
        }

        return [.. placements.OrderBy(p => p.NodeId, StringComparer.Ordinal)];

        Box BoxAt(string id, double atX, double atY) => new(id, atX, atY, sizes[id].Width, sizes[id].Height);

        // A level branch: ordered by hops from the riser it hangs off, then by element id, and
        // stepped out to the right one slot at a time. Ordering by hop first is what puts the
        // fixtures — always the far end of a run — furthest from the stack.
        void AddChain(
            IEnumerable<string> ids, Dictionary<string, int> hops, int column, int levelIndex,
            double baseOffset)
        {
            var ordered = ids
                .Where(hops.ContainsKey)
                .OrderBy(id => hops[id])
                .ThenBy(id => nodesById[id].ElementId)
                .ThenBy(id => id, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered)
            {
                occupants.Add(new Occupant(
                    id, levelIndex, column, Tier: 1, Rank: hops[id],
                    Offset: baseOffset + hops[id] * _options.BranchSpacing, Fraction: 0,
                    nodesById[id].ElementId));
            }
        }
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

    /// <summary>
    /// Breadth-first discovery index per node, started at the root — <see cref="SystemGraph.RootNodeId"/>
    /// when it names a real node, otherwise the busiest node on the lowest occupied level (the
    /// building drain of a sanitary graph, the service entry of a supply one). Everything the
    /// root cannot reach is discovered afterwards in element-id order. This is the order riser
    /// columns are laid out left to right in.
    /// </summary>
    private static Dictionary<string, int> DiscoveryOrder(
        SystemGraph graph, Dictionary<string, List<string>> adjacency,
        Dictionary<string, int> levelOf, Dictionary<string, SysNode> nodesById)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);

        var seeds = new List<string>();
        if (graph.RootNodeId is not null && nodesById.ContainsKey(graph.RootNodeId))
        {
            seeds.Add(graph.RootNodeId);
        }
        else if (levelOf.Count > 0)
        {
            int lowest = levelOf.Values.Min();
            var candidate = levelOf
                .Where(kv => kv.Value == lowest)
                .Select(kv => kv.Key)
                .OrderByDescending(id => adjacency[id].Count)
                .ThenBy(id => nodesById[id].ElementId)
                .ThenBy(id => id, StringComparer.Ordinal)
                .FirstOrDefault();

            if (candidate is not null) seeds.Add(candidate);
        }

        seeds.AddRange(graph.Nodes
            .OrderBy(n => n.ElementId)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .Select(n => n.Id));

        foreach (var seed in seeds)
        {
            if (order.ContainsKey(seed)) continue;

            var queue = new Queue<string>();
            order[seed] = order.Count;
            queue.Enqueue(seed);

            while (queue.Count > 0)
            {
                foreach (var neighbour in adjacency[queue.Dequeue()])
                {
                    if (order.ContainsKey(neighbour)) continue;
                    order[neighbour] = order.Count;
                    queue.Enqueue(neighbour);
                }
            }
        }

        return order;
    }

    /// <summary>
    /// Riser stacks: connected components of the sub-graph of edges whose two ends sit on
    /// different levels, numbered left to right in discovery order. A node in no such edge is
    /// absent from the result and is drawn as a branch instead.
    /// </summary>
    private static Dictionary<string, int> BuildStacks(
        SystemGraph graph, Dictionary<string, int> levelOf, Dictionary<string, int> discovery,
        out int columnCount)
    {
        var riser = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!levelOf.TryGetValue(edge.SourceId, out var a)) continue;
            if (!levelOf.TryGetValue(edge.TargetId, out var b)) continue;
            if (a == b) continue;

            Add(edge.SourceId, edge.TargetId);
            Add(edge.TargetId, edge.SourceId);
        }

        var stackOf = new Dictionary<string, int>(StringComparer.Ordinal);
        columnCount = 0;

        foreach (var id in riser.Keys.OrderBy(id => discovery[id]))
        {
            if (stackOf.ContainsKey(id)) continue;

            int stack = columnCount++;
            var queue = new Queue<string>();
            stackOf[id] = stack;
            queue.Enqueue(id);

            while (queue.Count > 0)
            {
                foreach (var neighbour in riser[queue.Dequeue()])
                {
                    if (stackOf.ContainsKey(neighbour)) continue;
                    stackOf[neighbour] = stack;
                    queue.Enqueue(neighbour);
                }
            }
        }

        return stackOf;

        void Add(string from, string to)
        {
            if (!riser.TryGetValue(from, out var set))
                riser[from] = set = new SortedSet<string>(StringComparer.Ordinal);

            set.Add(to);
        }
    }

    /// <summary>Which nodes a riser edge reaches from below (Up) and from above (Down).</summary>
    private static (HashSet<string> Up, HashSet<string> Down) RiserDegrees(
        SystemGraph graph, Dictionary<string, int> levelOf)
    {
        var up = new HashSet<string>(StringComparer.Ordinal);
        var down = new HashSet<string>(StringComparer.Ordinal);

        foreach (var edge in graph.Edges)
        {
            if (!levelOf.TryGetValue(edge.SourceId, out var a)) continue;
            if (!levelOf.TryGetValue(edge.TargetId, out var b)) continue;
            if (a == b) continue;

            var (lower, higher) = a < b
                ? (edge.SourceId, edge.TargetId)
                : (edge.TargetId, edge.SourceId);

            up.Add(lower);
            down.Add(higher);
        }

        return (up, down);
    }

    /// <summary>
    /// Connected components of a node set under a neighbour relation. Both the components and
    /// the nodes inside each one come out in discovery order.
    /// </summary>
    private static List<List<string>> Components(
        List<string> nodes, Func<string, List<string>> neighbours, Dictionary<string, int> discovery)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var components = new List<List<string>>();

        foreach (var start in nodes.OrderBy(id => discovery[id]))
        {
            if (!seen.Add(start)) continue;

            var component = new List<string> { start };
            var queue = new Queue<string>();
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                foreach (var neighbour in neighbours(queue.Dequeue()))
                {
                    if (!seen.Add(neighbour)) continue;
                    component.Add(neighbour);
                    queue.Enqueue(neighbour);
                }
            }

            components.Add([.. component.OrderBy(id => discovery[id])]);
        }

        return components;
    }

    /// <summary>Hop distance from a set of sources, over the supplied neighbour relation.</summary>
    private static Dictionary<string, int> Hops(
        IEnumerable<string> sources, Func<string, List<string>> neighbours)
    {
        var hops = new Dictionary<string, int>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        foreach (var source in sources)
        {
            if (hops.TryAdd(source, 0)) queue.Enqueue(source);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var neighbour in neighbours(current))
            {
                if (!hops.TryAdd(neighbour, hops[current] + 1)) continue;
                queue.Enqueue(neighbour);
            }
        }

        return hops;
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

        double left = drawing.Count == 0 ? 0 : drawing.Max(b => b.Right) + _options.RiserSpacing;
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
