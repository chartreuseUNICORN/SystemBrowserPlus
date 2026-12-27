namespace SbPlus.Core.Editing;

/// <summary>
/// A measured stretch of a run. <see cref="Length"/> is real model length in any one unit used
/// throughout the run. Only a straight, rigid pipe or duct can be split; fittings and flex carry
/// length but cannot take a component. <see cref="NodeIndex"/> is the entry of
/// <see cref="ConductorRun.NodeIds"/> the piece belongs to. A tapped pipe contributes one piece per stretch between taps.
/// </summary>
public sealed record RunPiece(int NodeIndex, double Length, bool CanSplit);

public enum PlacementOutcome
{
    /// <summary>The component fits; see <see cref="Placement.PieceIndex"/> and offset.</summary>
    Placed,

    /// <summary>The run has nothing that can be split.</summary>
    NoStraightPiece,

    /// <summary>There are straight pieces, but none is long enough.</summary>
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

    /// <summary>Longest straight piece the run offers, or 0 when it has none.</summary>
    public double LongestAvailable { get; init; }
}

/// <summary>Turns a point on a schematic run into a place on a real pipe.</summary>
public static class RunPlacement
{
    private const double Tolerance = 1e-9;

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

    /// <summary>
    /// Finds the closest spot to <paramref name="distance"/> where a component of
    /// <paramref name="componentLength"/> fits on one straight piece with at least
    /// <paramref name="endClearance"/> of pipe left on both sides. Equal distances favour the
    /// earlier piece.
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
        var longest = 0.0;
        var hasStraight = false;
        var bestIndex = -1;
        var bestOffset = 0.0;
        var bestShift = double.PositiveInfinity;
        var start = 0.0;

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (piece.CanSplit && piece.Length > Tolerance)
            {
                hasStraight = true;
                longest = Math.Max(longest, piece.Length);

                if (piece.Length + Tolerance >= required)
                {
                    // Max guards the exact-fit case, where rounding can put the bounds out of order.
                    var offset = Math.Clamp(distance - start, margin, Math.Max(margin, piece.Length - margin));
                    var shift = start + offset - distance;
                    if (Math.Abs(shift) + Tolerance < Math.Abs(bestShift))
                    {
                        bestIndex = i;
                        bestOffset = offset;
                        bestShift = shift;
                    }
                }
            }

            start += piece.Length;
        }

        if (bestIndex < 0)
        {
            return new Placement
            {
                Outcome = hasStraight ? PlacementOutcome.TooShort : PlacementOutcome.NoStraightPiece,
                RequiredLength = required,
                LongestAvailable = longest,
            };
        }

        return new Placement
        {
            Outcome = PlacementOutcome.Placed,
            PieceIndex = bestIndex,
            OffsetInPiece = bestOffset,
            Shift = bestShift,
            RequiredLength = required,
            LongestAvailable = longest,
        };
    }
}
