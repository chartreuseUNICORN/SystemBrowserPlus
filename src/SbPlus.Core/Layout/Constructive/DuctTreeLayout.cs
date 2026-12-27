using SbPlus.Core.Model;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>Spacing of a <see cref="DuctTreeLayout"/>, in diagram units.</summary>
public sealed record DuctTreeOptions
{
    /// <summary>Between components that follow each other along a duct.</summary>
    public double RunGap { get; init; } = 30;

    /// <summary>Between neighbouring branches, and between a duct and what stands beside it.</summary>
    public double BranchGap { get; init; } = 14;
}

/// <summary>
/// Duct drawing that shows the junctions as built: the duct that goes straight on stays in line and
/// a branch turns off square, to the side it is on in plan. A branch is itself a straight duct with
/// branches, so the rule repeats. Every line of a branching system is one straight line and none
/// cross. The rules are in <c>docs/design/duct-layout.md</c>.
/// </summary>
public sealed class DuctTreeLayout(bool horizontal = false, DuctTreeOptions? options = null) : INodePlacer
{
    /// <summary>
    /// <see cref="SysNode.Metadata"/> key on the junction of a tapped duct: id of the duct's own
    /// connector for that tap. The connector cannot be told apart by direction, because Revit gives
    /// a tap on a duct the direction of the duct.
    /// </summary>
    public const string TapConnectorKey = "TapConnector";

    private readonly DuctTreeOptions _options = options ?? new DuctTreeOptions();

    public Placement Place(SystemGraph graph, IReadOnlyDictionary<string, (double Width, double Height)> sizes)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(sizes);

        var tree = new DuctTree(graph);
        var placed = new List<PlacedNode>(graph.Nodes.Count);
        double edge = 0;
        foreach (var root in tree.Roots)
        {
            var piece = PlaceRoot(tree, root, sizes);
            // Separate ducts stand side by side: to the right, or below when ducts run to the right.
            var shift = placed.Count == 0 ? 0
                : horizontal ? edge - 3 * _options.BranchGap - piece.VMax
                : edge + 3 * _options.BranchGap - piece.VMin;
            edge = shift + (horizontal ? piece.VMin : piece.VMax);
            foreach (var (id, u, v) in piece.Nodes)
                placed.Add(horizontal ? new PlacedNode(id, u, v + shift) : new PlacedNode(id, v + shift, -u));
        }

        return new Placement(placed, []);
    }

    /// <summary>
    /// Part of the drawing in its own directions: U along the duct, away from the root, and V to the
    /// left of that.
    /// </summary>
    private sealed class Piece
    {
        public List<(string Id, double U, double V)> Nodes { get; } = [];
        public double UMin = double.MaxValue, UMax = double.MinValue, VMin = double.MaxValue, VMax = double.MinValue;

        public void Cover(double uMin, double uMax, double vMin, double vMax)
        {
            UMin = Math.Min(UMin, uMin);
            UMax = Math.Max(UMax, uMax);
            VMin = Math.Min(VMin, vMin);
            VMax = Math.Max(VMax, vMax);
        }
    }

    private Piece PlaceRoot(DuctTree tree, string root, IReadOnlyDictionary<string, (double Width, double Height)> sizes)
    {
        var children = tree.Children(root);
        if (children.Count < 2) return PlaceRun(root, 0, !horizontal);

        // Equipment with several outlets, or supply and return together: one duct straight on from
        // it and the others next to that.
        var (along, across) = Half(root, !horizontal);
        var piece = new Piece();
        piece.Nodes.Add((root, 0, 0));
        piece.Cover(-along, along, -across, across);
        double? left = null;
        foreach (var child in children.OrderByDescending(tree.Size))
        {
            var run = PlaceRun(child, along + _options.RunGap, !horizontal);
            var v = left is null ? 0 : left.Value + 3 * _options.BranchGap - run.VMin;
            left = v + run.VMax;
            foreach (var (id, u, w) in run.Nodes) piece.Nodes.Add((id, u, w + v));
            piece.Cover(run.UMin, run.UMax, run.VMin + v, run.VMax + v);
        }

        return piece;

        (double Along, double Across) Half(string id, bool upright)
        {
            var (width, height) = sizes[id];
            return upright ? (height / 2, width / 2) : (width / 2, height / 2);
        }

        // One straight duct with everything that branches off it. Nothing in it comes closer to
        // U = 0, where it leaves its parent, than start.
        Piece PlaceRun(string first, double start, bool upright)
        {
            var run = new List<string>();
            for (var next = first; next is not null; next = tree.Straight(next)) run.Add(next);

            var result = new Piece();
            var clear = run.Max(id => Half(id, upright).Across) + _options.BranchGap;
            double? end = null;
            double takenLeft = start - _options.BranchGap, takenRight = takenLeft;
            foreach (var id in run)
            {
                var (half, across) = Half(id, upright);
                var u = end is null ? start + half : end.Value + _options.RunGap + half;

                var branches = new List<(Piece Piece, bool Left, bool First)>();
                foreach (var (child, side) in tree.Branches(id))
                {
                    var piece = PlaceRun(child, clear, !upright);
                    bool usedLeft = branches.Any(b => b.Left), usedRight = branches.Any(b => !b.Left);
                    // The side it is on in plan, unless another branch of this junction has it;
                    // where plan does not say, such as a drop, the side with more room.
                    var isLeft = side != 0 ? side > 0 : takenLeft - Low(piece, true) <= takenRight - Low(piece, false);
                    if (isLeft ? usedLeft && !usedRight : usedRight && !usedLeft) isLeft = !isLeft;
                    var isFirst = isLeft ? !usedLeft : !usedRight;
                    branches.Add((piece, isLeft, isFirst));
                    if (isFirst)
                        u = Math.Max(u, (isLeft ? takenLeft : takenRight) + _options.BranchGap - Low(piece, isLeft));
                }

                foreach (var (piece, isLeft, isFirst) in branches)
                {
                    // A third branch has no side left; it goes further on and its line bends.
                    var taken = isLeft ? takenLeft : takenRight;
                    var at = isFirst ? u : Math.Max(u, taken + _options.BranchGap - Low(piece, isLeft));
                    foreach (var (node, pu, pv) in piece.Nodes)
                        result.Nodes.Add((node, isLeft ? at - pv : at + pv, isLeft ? pu : -pu));
                    double low = at + Low(piece, isLeft), high = at + (isLeft ? -piece.VMin : piece.VMax);
                    result.Cover(low, high, isLeft ? piece.UMin : -piece.UMax, isLeft ? piece.UMax : -piece.UMin);
                    if (isLeft) takenLeft = high;
                    else takenRight = high;
                }

                result.Nodes.Add((id, u, 0));
                result.Cover(u - half, u + half, -across, across);
                end = u + half;
            }

            return result;

            // How far a branch reaches back along this duct from where it leaves.
            static double Low(Piece piece, bool left) => left ? -piece.VMax : piece.VMin;
        }
    }
}
