using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>One line end that needs a connection point, in screen orientation (Y down).</summary>
/// <param name="Dx">Neighbour centre minus component centre.</param>
/// <param name="Dy">Neighbour centre minus component centre, Y down.</param>
/// <param name="FlowsIn">True/false when the flow direction is known, null when it is not.</param>
/// <param name="Wide">Whether it joins the wide end of a tapered fitting, null when that is not known.</param>
/// <param name="StraightOnTo">Index of the line that continues this one straight through the component, null when none does.</param>
/// <param name="Port">Name of the connection point it belongs to, null when any will do.</param>
internal readonly record struct LineEnd(
    double Dx, double Dy, bool? FlowsIn, bool? Wide = null, int? StraightOnTo = null, string? Port = null);

/// <summary>Where a line end attaches, relative to the component centre (Y down).</summary>
internal readonly record struct Attachment(double X, double Y, Side Side);

/// <summary>
/// Chooses the rotation of a symbol and the connection point of each line end so that lines
/// leave towards their neighbours and directional symbols point with the flow.
/// </summary>
internal static class PortAssigner
{
    /// <summary>Exhaustive search tries ports^lines combinations; past this many, lines pick in turn.</summary>
    private const double MaxCombinations = 5000;

    private const double ReusePenalty = 3;
    private const double WrongFlowPenalty = 2.5;
    private const double WrongEndPenalty = 2.5;

    /// <summary>More than every other cost together: a circuit never leaves from another circuit's breaker.</summary>
    private const double WrongPortPenalty = 20;

    /// <summary>For a straight run that would turn a corner in the symbol, such as the run of a tee drawn as its branch.</summary>
    private const double BentRunPenalty = 2.5;

    /// <summary>
    /// Layers are far apart along the flow axis but a neighbour can sit far off to the side
    /// within the next layer; damping the cross axis keeps lines leaving along the flow.
    /// </summary>
    private const double CrossAxisWeight = 0.12;

    public static (int QuarterTurns, Attachment[] Ends) Assign(
        SymbolGlyph? glyph, double width, double height, SnapMode snap, IReadOnlyList<LineEnd> ends, bool horizontalFlow)
    {
        var directions = ends.Select(e => Bias(e, horizontalFlow)).ToArray();

        var turns = 0;
        int[] ports = [];
        if (glyph is { Ports.Count: > 0 })
            (turns, ports, _) = Fit(glyph, ends, directions);

        if (glyph is { Ports.Count: > 0 } && snap == SnapMode.ConnectionPoints)
        {
            var fixedEnds = new Attachment[ends.Count];
            for (var i = 0; i < ends.Count; i++)
                fixedEnds[i] = Rotate(glyph.Ports[ports[i]], turns);
            return (turns, fixedEnds);
        }

        if (glyph is not null)
            (width, height) = turns % 2 == 0 ? (glyph.Width, glyph.Height) : (glyph.Height, glyph.Width);

        return (turns, OnSides(width, height, snap, ends, directions));
    }

    /// <summary>How badly a glyph's fixed points suit the neighbours; lower is better.</summary>
    public static double Mismatch(SymbolGlyph glyph, IReadOnlyList<LineEnd> ends, bool horizontalFlow) =>
        Fit(glyph, ends, ends.Select(e => Bias(e, horizontalFlow)).ToArray()).Cost;

    private static (int Turns, int[] Ports, double Cost) Fit(
        SymbolGlyph glyph, IReadOnlyList<LineEnd> ends, (double X, double Y)[] directions)
    {
        var best = (Turns: 0, Ports: new int[ends.Count], Cost: double.MaxValue);
        for (var turns = 0; turns < (glyph.Rotates ? 4 : 1); turns++)
        {
            var costs = new double[ends.Count, glyph.Ports.Count];
            for (var e = 0; e < ends.Count; e++)
            {
                for (var p = 0; p < glyph.Ports.Count; p++)
                {
                    var (ox, oy) = Outward(Turn(glyph.Ports[p].Side, turns));
                    var cost = 1 - (ox * directions[e].X + oy * directions[e].Y);
                    var flow = glyph.Ports[p].Flow;
                    if (flow != PortFlow.Any && ends[e].FlowsIn is { } flowsIn && flowsIn != (flow == PortFlow.In))
                        cost += WrongFlowPenalty;
                    if (glyph.Ports[p].Wide is { } isWide && ends[e].Wide is { } wide && wide != isWide)
                        cost += WrongEndPenalty;
                    if (ends[e].Port is { } name && name != glyph.Ports[p].Name)
                        cost += WrongPortPenalty;
                    costs[e, p] = cost;
                }
            }

            var (ports, total) = Math.Pow(glyph.Ports.Count, ends.Count) <= MaxCombinations
                ? Exhaustive(costs, (e, p, f) => ends[e].StraightOnTo is { } on && on < e && !AreOpposite(glyph.Ports[p].Side, glyph.Ports[f[on]].Side))
                : Greedy(costs);
            if (total < best.Cost - 1e-9)
                best = (turns, ports, total);
        }

        return best;
    }

    private static (int[] Ports, double Cost) Exhaustive(double[,] costs, Func<int, int, int[], bool> bendsRun)
    {
        int lines = costs.GetLength(0), portCount = costs.GetLength(1);
        var current = new int[lines];
        var best = new int[lines];
        var bestCost = double.MaxValue;
        var uses = new int[portCount];

        void Search(int line, double cost)
        {
            if (cost >= bestCost - 1e-9) return;
            if (line == lines)
            {
                bestCost = cost;
                current.CopyTo(best, 0);
                return;
            }

            for (var p = 0; p < portCount; p++)
            {
                current[line] = p;
                var extra = (uses[p] > 0 ? ReusePenalty : 0) + (bendsRun(line, p, current) ? BentRunPenalty : 0);
                uses[p]++;
                Search(line + 1, cost + costs[line, p] + extra);
                uses[p]--;
            }
        }

        Search(0, 0);
        return (best, bestCost);
    }

    private static (int[] Ports, double Cost) Greedy(double[,] costs)
    {
        var ports = new int[costs.GetLength(0)];
        var uses = new int[costs.GetLength(1)];
        double total = 0;
        for (var e = 0; e < ports.Length; e++)
        {
            var best = double.MaxValue;
            for (var p = 0; p < uses.Length; p++)
            {
                var cost = costs[e, p] + (uses[p] > 0 ? ReusePenalty : 0);
                if (cost < best - 1e-9) (best, ports[e]) = (cost, p);
            }

            uses[ports[e]]++;
            total += best;
        }

        return (ports, total);
    }

    private static Attachment[] OnSides(
        double width, double height, SnapMode snap, IReadOnlyList<LineEnd> ends, (double X, double Y)[] directions)
    {
        var result = new Attachment[ends.Count];
        var sides = directions.Select(FacingSide).ToArray();

        foreach (var side in Enum.GetValues<Side>())
        {
            var upright = side is Side.Left or Side.Right;
            var length = upright ? height : width;
            var onSide = Enumerable.Range(0, ends.Count)
                .Where(i => sides[i] == side)
                .OrderBy(i => upright ? ends[i].Dy : ends[i].Dx)
                .ThenBy(i => i)
                .ToList();

            for (var rank = 0; rank < onSide.Count; rank++)
            {
                var i = onSide[rank];
                var along = snap switch
                {
                    SnapMode.SideCenters => 0,
                    SnapMode.AnywhereOnSide => Math.Clamp(
                        upright ? ends[i].Dy : ends[i].Dx, -length / 2 * 0.8, length / 2 * 0.8),
                    // Even shares, in neighbour order, so lines on one side never cross each other.
                    _ => length * ((rank + 1.0) / (onSide.Count + 1) - 0.5),
                };
                var (ox, oy) = Outward(side);
                result[i] = upright
                    ? new Attachment(ox * width / 2, along, side)
                    : new Attachment(along, oy * height / 2, side);
            }
        }

        return result;
    }

    private static (double X, double Y) Bias(LineEnd end, bool horizontalFlow)
    {
        var x = horizontalFlow ? end.Dx : end.Dx * CrossAxisWeight;
        var y = horizontalFlow ? end.Dy * CrossAxisWeight : end.Dy;
        var length = Math.Sqrt(x * x + y * y);
        return length < 1e-9 ? (0, 0) : (x / length, y / length);
    }

    private static Side FacingSide((double X, double Y) d) =>
        Math.Abs(d.X) >= Math.Abs(d.Y)
            ? d.X >= 0 ? Side.Right : Side.Left
            : d.Y >= 0 ? Side.Bottom : Side.Top;

    internal static (double X, double Y) Outward(Side side) => side switch
    {
        Side.Right => (1, 0),
        Side.Bottom => (0, 1),
        Side.Left => (-1, 0),
        _ => (0, -1),
    };

    private static bool AreOpposite(Side a, Side b) => Turn(a, 2) == b;

    // Side is declared in clockwise screen order, so a quarter turn is the next value.
    private static Side Turn(Side side, int quarterTurns) => (Side)(((int)side + quarterTurns) % 4);

    private static Attachment Rotate(GlyphPort port, int quarterTurns)
    {
        double x = port.X, y = port.Y;
        for (var i = 0; i < quarterTurns; i++)
            (x, y) = (-y, x);
        return new Attachment(x, y, Turn(port.Side, quarterTurns));
    }
}
