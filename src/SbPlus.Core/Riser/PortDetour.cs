using SbPlus.Core.Symbols;

namespace SbPlus.Core.Riser;

/// <summary>
/// Leads the lines of one piece of equipment from where the riser layout brings them in to the
/// connection points of its symbol, on tracks around the symbol where a point is on another side.
/// </summary>
internal static class PortDetour
{
    private const double FirstTrack = 6;
    private const double TrackGap = 5;
    /// <summary>The tracks stay within the space the layout keeps free around equipment.</summary>
    private const double LastTrack = 19;
    /// <summary>Up to this many lines, every order of the tracks is tried.</summary>
    private const int TriedInFull = 4;

    /// <param name="Before">The corner the line comes from.</param>
    /// <param name="End">Where the layout ends it, on side <paramref name="From"/> of the symbol's box.</param>
    /// <param name="To">Its connection point, from the centre of the symbol.</param>
    public readonly record struct Line(Pt Before, Pt End, Side From, Attachment To);

    /// <summary>The points that replace the end of each line, connection point last.</summary>
    public static List<Pt>[] Find(Pt center, double width, double height, IReadOnlyList<Line> lines)
    {
        var bends = Enumerable.Range(0, lines.Count).Where(i => !IsThere(center, lines[i])).ToList();
        var paths = lines.Select(l => new List<Pt> { l.End, Tip(center, l) }).ToArray();
        if (bends.Count == 0) return paths;

        var gap = Math.Min(TrackGap, (LastTrack - FirstTrack) / Math.Max(1, bends.Count - 1));
        var best = double.MaxValue;
        var result = paths;
        foreach (var order in bends.Count <= TriedInFull ? Orders(bends.Count) : [Enumerable.Range(0, bends.Count).ToArray()])
        {
            // Which way round each line goes, one bit per line.
            for (var ways = 0; ways < 1 << Math.Min(bends.Count, TriedInFull); ways++)
            {
                var tried = paths.ToArray();
                for (var b = 0; b < bends.Count; b++)
                {
                    var line = lines[bends[b]];
                    tried[bends[b]] = Around(center, width, height, line, FirstTrack + gap * order[b], (ways >> b & 1) == 0);
                }

                var cost = Cost(lines, tried);
                if (cost < best - 1e-9) (best, result) = (cost, tried);
            }
        }

        return result;
    }

    private static Pt Tip(Pt center, Line line) => new(center.X + line.To.X, center.Y + line.To.Y);

    private static Pt Out(Pt from, Side side, double by) =>
        PortAssigner.Outward(side) is var (x, y) ? new Pt(from.X + x * by, from.Y + y * by) : from;

    private static bool IsThere(Pt center, Line line)
    {
        var edge = Out(Tip(center, line), line.To.Side, line.To.Inset);
        return line.From == line.To.Side && Math.Abs(edge.X - line.End.X) + Math.Abs(edge.Y - line.End.Y) < 0.5;
    }

    private static List<Pt> Around(Pt center, double width, double height, Line line, double track, bool clockwise)
    {
        // A short last leg leaves less room to turn off it.
        var leg = Math.Abs(line.Before.X - line.End.X) + Math.Abs(line.Before.Y - line.End.Y);
        track = Math.Min(track, leg * 0.8);
        var tip = Tip(center, line);
        var edge = Out(tip, line.To.Side, line.To.Inset);
        Pt start = Out(line.End, line.From, track), end = Out(edge, line.To.Side, track);

        var ring = clockwise ? Clockwise(start, line.From, end, line.To.Side) : Clockwise(end, line.To.Side, start, line.From);
        if (!clockwise) ring.Reverse();
        return [.. ring, tip];

        List<Pt> Clockwise(Pt a, Side from, Pt b, Side to)
        {
            // Sides are declared in clockwise order; Y runs down.
            var corners = ((int)to - (int)from + 4) % 4;
            var ahead = from switch { Side.Right => b.Y - a.Y, Side.Bottom => a.X - b.X, Side.Left => a.Y - b.Y, _ => b.X - a.X };
            if (corners == 0 && ahead < 0) corners = 4;
            var points = new List<Pt> { a };
            for (var i = 0; i < corners; i++)
            {
                double x = width / 2 + track, y = height / 2 + track;
                points.Add((((int)from + i) % 4) switch
                {
                    (int)Side.Right => new Pt(center.X + x, center.Y + y),
                    (int)Side.Bottom => new Pt(center.X - x, center.Y + y),
                    (int)Side.Left => new Pt(center.X - x, center.Y - y),
                    _ => new Pt(center.X + x, center.Y - y),
                });
            }

            points.Add(b);
            return points;
        }
    }

    private static double Cost(IReadOnlyList<Line> lines, List<Pt>[] paths)
    {
        double cost = 0;
        var whole = paths.Select((p, i) => p.Prepend(lines[i].Before).ToList()).ToArray();
        for (var i = 0; i < whole.Length; i++)
        {
            for (var a = 1; a < whole[i].Count; a++)
            {
                Pt p = whole[i][a - 1], q = whole[i][a];
                if (a > 1) cost += 0.01 * (Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y));
                for (var j = i + 1; j < whole.Length; j++)
                    for (var b = 1; b < whole[j].Count; b++)
                        cost += Conflict(p, q, whole[j][b - 1], whole[j][b]);
            }
        }

        return cost;
    }

    /// <summary>What it costs that two pieces of line cross, or worse, run on top of each other.</summary>
    private static double Conflict(Pt a, Pt b, Pt c, Pt d)
    {
        const double near = 3;
        double left = Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)), right = Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
        double top = Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)), bottom = Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        bool level = Math.Abs(a.Y - b.Y) < 0.01, otherLevel = Math.Abs(c.Y - d.Y) < 0.01;
        if (level != otherLevel) return right >= left - 0.01 && bottom >= top - 0.01 ? 10 : 0;
        var (common, apart) = level ? (right - left, top - bottom) : (bottom - top, left - right);
        return common > 1 && apart < near ? 50 : 0;
    }

    private static IEnumerable<int[]> Orders(int count)
    {
        if (count == 0) return [[]];
        return Orders(count - 1).SelectMany(o => Enumerable.Range(0, count)
            .Select(at => o.Take(at).Append(count - 1).Concat(o.Skip(at)).ToArray()));
    }
}
