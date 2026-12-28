namespace SbPlus.Core.Editing;

/// <summary>
/// A measured stretch of a run. <see cref="Length"/> is real model length in any one unit used
/// throughout the run. Only a straight, rigid pipe or duct can be split; fittings and flex carry
/// length but cannot take a component. <see cref="NodeIndex"/> is the entry of
/// <see cref="ConductorRun.NodeIds"/> the piece belongs to. A tapped pipe contributes one piece per stretch between taps.
/// </summary>
public sealed record RunPiece(int NodeIndex, double Length, bool CanSplit)
{
    /// <summary>Length at the start and end that a branch tapped into the side already takes up.</summary>
    public double TakenAtStart { get; init; }

    /// <inheritdoc cref="TakenAtStart"/>
    public double TakenAtEnd { get; init; }
}

public enum PlacementOutcome
{
    /// <summary>The component fits; see <see cref="Placement.PieceIndex"/> and offset.</summary>
    Placed,

    /// <summary>The spot is on a fitting or something else that cannot be split.</summary>
    NotStraight,

    /// <summary>The straight piece at the spot is not long enough.</summary>
    TooShort,
}

public sealed record Placement
{
    public required PlacementOutcome Outcome { get; init; }

    /// <summary>Index into the pieces passed in, or -1 when not placed.</summary>
    public int PieceIndex { get; init; } = -1;

    /// <summary>Component centre, measured from the start of its piece.</summary>
    public double OffsetInPiece { get; init; }

    /// <summary>How far the centre moved from the requested point to fit. Negative is toward the start.</summary>
    public double Shift { get; init; }

    /// <summary>Shortest straight piece that would accept the component.</summary>
    public required double RequiredLength { get; init; }

    /// <summary>Free length of the straight piece at the spot, or 0 when there is none.</summary>
    public double AvailableLength { get; init; }
}

/// <summary>The room on one side of a component that is already in a line.</summary>
/// <param name="Reach">From the component's centre to the end of the straight, or to the nearest branch.</param>
/// <param name="Touches">A fitting is joined straight to the component, so it stays against it.</param>
public sealed record SideRoom(double Reach, bool Touches);

/// <summary>Turns a point on a schematic run into a place on a real pipe.</summary>
public static class RunPlacement
{
    private const double Tolerance = 1e-9;

    /// <summary>How far measured lengths may be off, in the unit of the run.</summary>
    private const double FitTolerance = 1e-6;

    /// <summary>Distance along the run for a fraction of its real length, clamped to [0, 1].</summary>
    public static double DistanceAtFraction(IReadOnlyList<RunPiece> pieces, double fraction) =>
        Math.Clamp(fraction, 0.0, 1.0) * pieces.Sum(p => p.Length);

    /// <summary>
    /// Distance along the run for a drop point. A piece's <see cref="RunPiece.NodeIndex"/> links it
    /// to the run; anchors and zero-length joints may have no piece of their own.
    /// </summary>
    /// <param name="lastNode">Index of the run's last node.</param>
    public static double DistanceAt(IReadOnlyList<RunPiece> pieces, DropPoint point, int lastNode) => point switch
    {
        DropPoint.Fraction f => DistanceAtFraction(pieces, f.Value),
        DropPoint.BetweenNodes b => Between(pieces, b, lastNode),
        DropPoint.MiddleOfNode m => MiddleOf(pieces, m.Index),
        _ => throw new ArgumentOutOfRangeException(nameof(point)),
    };

    private static double Between(IReadOnlyList<RunPiece> pieces, DropPoint.BetweenNodes point, int lastNode)
    {
        var from = point.Index == 0 ? 0 : MiddleOf(pieces, point.Index);
        var to = point.Index + 1 == lastNode ? pieces.Sum(p => p.Length) : MiddleOf(pieces, point.Index + 1);
        return from + (to - from) * Math.Clamp(point.Along, 0.0, 1.0);
    }

    private static double MiddleOf(IReadOnlyList<RunPiece> pieces, int node) =>
        pieces.Where(p => p.NodeIndex < node).Sum(p => p.Length)
        + pieces.Where(p => p.NodeIndex == node).Sum(p => p.Length) / 2;

    /// <summary>Index of the piece at <paramref name="distance"/>, or -1 when there is none.</summary>
    public static int PieceAt(IReadOnlyList<RunPiece> pieces, double distance)
    {
        var start = 0.0;
        for (var i = 0; i < pieces.Count; i++)
        {
            if (distance >= start - Tolerance && distance <= start + pieces[i].Length + Tolerance) return i;
            start += pieces[i].Length;
        }

        return -1;
    }

    /// <summary>
    /// Finds the new centre for a component that slides, or is swapped for one of another length,
    /// between the same two neighbours. It keeps <paramref name="endClearance"/> on both sides, or
    /// less where there is less already, so what stands close to an end may stay there.
    /// <see cref="Placement.OffsetInPiece"/> and <paramref name="wanted"/> are measured from the
    /// centre it has now, positive toward <paramref name="after"/>.
    /// </summary>
    public static Placement Refit(
        SideRoom before, SideRoom after, double currentLength, double wanted, double length, double endClearance)
    {
        var half = currentLength / 2;
        // It stands there now, so a branch that seems to reach into it leaves at least its own half.
        var (reachBefore, reachAfter) = (Math.Max(before.Reach, half), Math.Max(after.Reach, half));
        var (clearBefore, clearAfter) = (Clearance(before, reachBefore), Clearance(after, reachAfter));

        var first = -reachBefore + clearBefore + length / 2;
        var last = reachAfter - clearAfter - length / 2;
        var center = before.Touches ? first : after.Touches ? last : Math.Clamp(wanted, first, Math.Max(first, last));
        var fits = last - first > -FitTolerance;
        return new Placement
        {
            Outcome = fits ? PlacementOutcome.Placed : PlacementOutcome.TooShort,
            PieceIndex = fits ? 0 : -1,
            OffsetInPiece = center,
            Shift = center - wanted,
            RequiredLength = length + clearBefore + clearAfter,
            AvailableLength = reachBefore + reachAfter,
        };

        double Clearance(SideRoom side, double reach) => side.Touches ? 0 : Math.Min(endClearance, reach - half);
    }

    /// <summary>
    /// Places a component of <paramref name="componentLength"/> on the straight piece at
    /// <paramref name="distance"/>, moved along that piece just enough to leave
    /// <paramref name="endClearance"/> on both sides. It never goes to another piece: when this one
    /// has no room, the caller should say so. A spot where two pieces meet belongs to both.
    /// </summary>
    public static Placement Locate(
        IReadOnlyList<RunPiece> pieces,
        double distance,
        double componentLength,
        double endClearance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(componentLength);
        ArgumentOutOfRangeException.ThrowIfNegative(endClearance);

        var margin = componentLength / 2 + endClearance;
        var required = 2 * margin;
        var available = 0.0;
        var hasStraight = false;
        Placement? best = null;
        var start = 0.0;

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var length = piece.Length;
            var free = Math.Max(0, length - piece.TakenAtStart - piece.TakenAtEnd);
            var isHere = distance >= start - Tolerance && distance <= start + length + Tolerance;
            if (isHere && piece.CanSplit && length > Tolerance)
            {
                hasStraight = true;
                available = Math.Max(available, free);
                if (free + Tolerance >= required)
                {
                    // Max guards the exact-fit case, where rounding can put the bounds out of order.
                    var first = piece.TakenAtStart + margin;
                    var offset = Math.Clamp(distance - start, first, Math.Max(first, length - piece.TakenAtEnd - margin));
                    var shift = start + offset - distance;
                    if (best is null || Math.Abs(shift) + Tolerance < Math.Abs(best.Shift))
                    {
                        best = new Placement
                        {
                            Outcome = PlacementOutcome.Placed, PieceIndex = i, OffsetInPiece = offset, Shift = shift,
                            RequiredLength = required, AvailableLength = free,
                        };
                    }
                }
            }

            start += length;
        }

        return best ?? new Placement
        {
            Outcome = hasStraight ? PlacementOutcome.TooShort : PlacementOutcome.NotStraight,
            RequiredLength = required,
            AvailableLength = available,
        };
    }
}
