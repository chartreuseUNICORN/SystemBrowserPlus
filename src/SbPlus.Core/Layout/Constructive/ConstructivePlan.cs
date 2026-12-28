using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Layout.Constructive;

/// <summary>
/// Marks a drawing whose components are placed by drafting rules rather than by MSAGL. Travels as the
/// drawing graph's <c>UserData</c>. <see cref="SchematicLayoutEngine"/> asks the placer for positions
/// and then routes the lines as for any other drawing, so components can still be dragged.
/// </summary>
public sealed class ConstructivePlan
{
    /// <summary>Clear space between a floor's name and the drawing.</summary>
    private const double NameGap = 10;

    private IReadOnlyList<FloorLine> _placedFloors = [];
    private double _nameWidth;

    public required SystemGraph Graph { get; init; }
    public required INodePlacer Placer { get; init; }

    /// <summary>Whether symbols face left and right rather than up and down.</summary>
    public required bool Horizontal { get; init; }

    /// <summary>
    /// Whether lines keep to the top and bottom of components however far to the side they go.
    /// Otherwise a line to a distant neighbour may leave from the side that faces it.
    /// </summary>
    public bool LinesFollowRows { get; init; }

    /// <summary>
    /// Whether some components face the other way than <see cref="Horizontal"/>, so each needs room
    /// for its label on every side.
    /// </summary>
    public bool RunsTurn { get; init; }

    /// <summary>The floor lines to draw behind the pipes. Empty until the graph has been laid out, and
    /// for drawings that have none.</summary>
    public IReadOnlyList<FloorLine> Floors { get; private set; } = [];

    /// <summary>The most lines that were given room beside each other between two rows.</summary>
    internal int Tracks { get; private set; }

    /// <summary><see cref="Placement.Leaving"/> of the last layout.</summary>
    internal IReadOnlyDictionary<(string From, string To), (double X, double Y)> Leaving { get; private set; } =
        new Dictionary<(string From, string To), (double X, double Y)>();

    /// <summary>
    /// The whole drawing, floor names included. Kept here because MSAGL's SVG writer resets the
    /// graph's own box to its nodes and lines.
    /// </summary>
    public Rectangle Bounds { get; private set; }

    public static ConstructivePlan? Of(Graph graph) => graph.UserData as ConstructivePlan;

    /// <summary>Moves every node to where the placer wants it. Its outline must already have its size.</summary>
    internal void PlaceNodes(Graph graph, MeasureLabel measure)
    {
        var sizes = graph.Nodes.ToDictionary(
            n => n.Id, n => (n.GeometryNode.BoundingBox.Width, n.GeometryNode.BoundingBox.Height), StringComparer.Ordinal);
        var placement = Placer.Place(Graph, sizes);
        foreach (var node in placement.Nodes)
            graph.FindNode(node.NodeId).GeometryNode.Center = new Point(node.X, node.Y);
        foreach (var (id, ways) in placement.Ways)
            SymbolPlacement.Of(graph.FindNode(id))!.ArrangeBoard(ways);

        Tracks = placement.Tracks;
        Leaving = placement.Leaving;
        _placedFloors = placement.Floors;
        _nameWidth = _placedFloors.Select(f => measure(f.Name, RiserDiagram.FloorTextHeight).Width).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// Draws the floor lines out past everything on the drawing, with their names clear of it on the
    /// left, and returns the box that holds both. Called after every routing, so they follow a drag.
    /// </summary>
    internal Rectangle StretchFloors(Rectangle drawing)
    {
        if (_placedFloors.Count == 0) return Bounds = drawing;

        var left = Math.Min(_placedFloors.Min(f => f.Left), drawing.Left - _nameWidth - NameGap);
        var right = Math.Max(_placedFloors.Max(f => f.Right), drawing.Right + NameGap);
        Floors = _placedFloors.Select(f => f with { Left = left, Right = right }).ToList();

        drawing.Add(new Point(left, Floors.Min(f => f.Y) - 4));
        // The name stands on its line.
        drawing.Add(new Point(right, Floors.Max(f => f.Y) + 1.5 * RiserDiagram.FloorTextHeight));
        return Bounds = drawing;
    }
}
