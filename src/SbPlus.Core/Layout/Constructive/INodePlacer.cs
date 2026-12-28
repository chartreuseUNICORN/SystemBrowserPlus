using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>Where a node goes: the centre of its box, Y up.</summary>
public readonly record struct PlacedNode(string NodeId, double X, double Y);

/// <summary>Positions for every node of a graph, and the floor lines to draw behind them, if any.</summary>
public sealed record Placement(IReadOnlyList<PlacedNode> Nodes, IReadOnlyList<FloorLine> Floors)
{
    /// <summary>For boards drawn with their circuits: how far each way is from the centre, by board and way.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Ways { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, double>>();

    /// <summary>The direction, Y up, in which the line to another node leaves a node, where that is not straight towards it.</summary>
    public IReadOnlyDictionary<(string From, string To), (double X, double Y)> Leaving { get; init; } =
        new Dictionary<(string From, string To), (double X, double Y)>();

    /// <summary>The most lines that were given room beside each other between two rows.</summary>
    public int Tracks { get; init; }
}

/// <summary>Computes positions from drafting rules. Lines are routed afterwards by the schematic engine.</summary>
public interface INodePlacer
{
    /// <param name="graph">The graph to place.</param>
    /// <param name="sizes">Width and height of every node, by node id.</param>
    Placement Place(SystemGraph graph, IReadOnlyDictionary<string, (double Width, double Height)> sizes);
}
