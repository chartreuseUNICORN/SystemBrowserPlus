using SbPlus.Core.Model;

namespace SbPlus.Core.Riser;

/// <summary>
/// Gives every tee its real shape: the two lines of its run leave in line, the branch leaves square.
/// The layout has already seen to most tees. At the rest, one line of the run is drawn opposite the
/// branch, and it is led round to the free fourth side of the tee. Elbows mean nothing on a
/// schematic, so that line may take the turns it needs; the tee may not.
/// </summary>
internal sealed class TeeShape
{
    /// <summary>A drawn line between two nodes, with the connection it stands for at either end.</summary>
    public sealed record Line(string A, string B, SysEdge AtA, SysEdge AtB, List<Pt> Route)
    {
        public List<Pt> Route { get; set; } = Route;
    }

    /// <summary>How far a line is led round, best first.</summary>
    private static readonly double[] Steps = [20, 26, 14];
    private const double Clearance = 5;

    private readonly IReadOnlyList<Line> _lines;
    private readonly RiserSkeleton _skeleton;
    private readonly Dictionary<string, (Pt Min, Pt Max)> _boxes;
    private readonly Dictionary<string, List<int>> _at = new(StringComparer.Ordinal);

    private TeeShape(IReadOnlyList<Line> lines, RiserSkeleton skeleton, Dictionary<string, Pt> positions, Func<string, (Pt Min, Pt Max)> box)
    {
        _lines = lines;
        _skeleton = skeleton;
        _boxes = positions.ToDictionary(p => p.Key, p =>
        {
            var (min, max) = box(p.Key);
            return (new Pt(p.Value.X + min.X, p.Value.Y + min.Y), new Pt(p.Value.X + max.X, p.Value.Y + max.Y));
        }, StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Route.Count < 2) continue;
            foreach (var id in new[] { lines[i].A, lines[i].B })
            {
                if (!_at.TryGetValue(id, out var list)) _at[id] = list = [];
                list.Add(i);
            }
        }
    }

    /// <param name="box">What a symbol and its label cover, from its centre.</param>
    public static void Straighten(
        IReadOnlyList<Line> lines, RiserSkeleton skeleton, Dictionary<string, Pt> positions, Func<string, (Pt Min, Pt Max)> box)
    {
        var shape = new TeeShape(lines, skeleton, positions, box);
        foreach (var tee in shape._at.Keys) shape.Straighten(tee);
    }

    private void Straighten(string tee)
    {
        var incident = _at[tee];
        if (incident.Count != 3 || incident.Distinct().Count() != 3 || Run(tee, incident) is not var (first, second)) return;
        var branch = incident.Single(i => i != first && i != second);
        (int X, int Y) a = Heading(tee, first), b = Heading(tee, second), c = Heading(tee, branch);
        if (a == Opposite(b) || a == b || a == c || b == c) return;

        // Of three different directions two are opposite: here the branch and one line of the run.
        if (a == Opposite(c)) LeadRound(tee, first, Opposite(b));
        else LeadRound(tee, second, Opposite(a));
    }

    private (int, int)? Run(string tee, List<int> on)
    {
        foreach (var (i, j) in new[] { (on[0], on[1]), (on[0], on[2]), (on[1], on[2]) })
        {
            if (_skeleton.IsRun(tee, EdgeAt(i), EdgeAt(j))) return (i, j);
        }

        return null;

        SysEdge EdgeAt(int line) => _lines[line].A == tee ? _lines[line].AtA : _lines[line].AtB;
    }

    private List<Pt> RouteFrom(string id, int line) => _lines[line].A == id
        ? _lines[line].Route
        : Enumerable.Reverse(_lines[line].Route).ToList();

    private (int X, int Y) Heading(string id, int line)
    {
        var route = RouteFrom(id, line);
        return (Sign(route[1].X - route[0].X), Sign(route[1].Y - route[0].Y));

        static int Sign(double d) => Math.Abs(d) < 0.01 ? 0 : Math.Sign(d);
    }

    private static (int X, int Y) Opposite((int X, int Y) d) => (-d.X, -d.Y);

    /// <summary>
    /// Makes a line leave a tee to another side: the whole first stretch moves over when the line
    /// turns after it, otherwise the line comes back to where it was. A line that would lie on
    /// something else is no answer; one that crosses another is taken when nothing better fits.
    /// </summary>
    private void LeadRound(string tee, int line, (int X, int Y) side)
    {
        var route = RouteFrom(tee, line);
        var ways = Ways(route, side).Where(w => IsClear(tee, line, w)).ToList();
        if (ways.Count == 0) return;
        var best = ways.MinBy(w => Crossings(line, w))!;
        if (_lines[line].A != tee) best.Reverse();
        _lines[line].Route = best;
    }

    private static IEnumerable<List<Pt>> Ways(List<Pt> route, (int X, int Y) side)
    {
        Pt from = route[0], to = route[1];
        static Pt Move(Pt p, (int X, int Y) d, double by) => new(p.X + d.X * by, p.Y + d.Y * by);

        if (route.Count > 2)
        {
            var next = route[2];
            var onward = (next.X - to.X) * side.X + (next.Y - to.Y) * side.Y;
            foreach (var step in Steps)
            {
                // Turning to the same side anyway, the line must still have some way to go after it.
                if (onward <= 0 || onward > step + Clearance)
                    yield return [from, Move(from, side, step), Move(to, side, step), .. route.Skip(2)];
            }
        }

        var length = Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y);
        var along = (X: Math.Sign(to.X - from.X), Y: Math.Sign(to.Y - from.Y));
        foreach (var step in Steps)
        {
            if (length < 2 * step) continue;
            var back = Move(from, along, step);
            yield return [from, Move(from, side, step), Move(back, side, step), back, .. route.Skip(1)];
        }
    }

    private bool IsClear(string tee, int line, List<Pt> way)
    {
        var far = _lines[line].A == tee ? _lines[line].B : _lines[line].A;
        for (var i = 1; i < way.Count; i++)
        {
            Pt min = new(Math.Min(way[i - 1].X, way[i].X), Math.Min(way[i - 1].Y, way[i].Y));
            Pt max = new(Math.Max(way[i - 1].X, way[i].X), Math.Max(way[i - 1].Y, way[i].Y));
            foreach (var (id, box) in _boxes)
            {
                // The line touches its own ends, but only with its last stretch.
                if ((id == tee && i == 1) || (id == far && i == way.Count - 1)) continue;
                if (id != tee && min.X < box.Max.X + 1 && max.X > box.Min.X - 1 && min.Y < box.Max.Y + 1 && max.Y > box.Min.Y - 1) return false;
            }

            var level = Math.Abs(way[i].Y - way[i - 1].Y) < 0.01;
            foreach (var (p, q) in Others(line))
            {
                if (Math.Abs(q.Y - p.Y) < 0.01 != level) continue;
                var apart = level ? Math.Abs(p.Y - min.Y) : Math.Abs(p.X - min.X);
                var shared = level
                    ? Math.Min(max.X, Math.Max(p.X, q.X)) - Math.Max(min.X, Math.Min(p.X, q.X))
                    : Math.Min(max.Y, Math.Max(p.Y, q.Y)) - Math.Max(min.Y, Math.Min(p.Y, q.Y));
                if (apart < Clearance && shared > 0.5) return false;
            }
        }

        return true;
    }

    private int Crossings(int line, List<Pt> way)
    {
        var count = 0;
        for (var i = 1; i < way.Count; i++)
            count += Others(line).Count(o => Cross(way[i - 1], way[i], o.From, o.To) || Cross(o.From, o.To, way[i - 1], way[i]));
        return count;

        static bool Cross(Pt a, Pt b, Pt c, Pt d) => Math.Abs(a.Y - b.Y) < 0.01 && Math.Abs(c.X - d.X) < 0.01
            && c.X > Math.Min(a.X, b.X) && c.X < Math.Max(a.X, b.X) && a.Y > Math.Min(c.Y, d.Y) && a.Y < Math.Max(c.Y, d.Y);
    }

    private IEnumerable<(Pt From, Pt To)> Others(int line)
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            if (i == line) continue;
            var route = _lines[i].Route;
            for (var j = 1; j < route.Count; j++) yield return (route[j - 1], route[j]);
        }
    }
}
