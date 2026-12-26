using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Model;
using Edge = Microsoft.Msagl.Drawing.Edge;

namespace SbPlus.Core.Riser;

/// <summary>A floor line across the drawing.</summary>
public readonly record struct FloorLine(string Name, double Left, double Right, double Y);

/// <summary>Text beside a line, such as a pipe size.</summary>
public readonly record struct LineText(string Text, Point Center);

/// <summary>A place where <see cref="Over"/> passes <see cref="Under"/> without joining; the lower line is broken.</summary>
public readonly record struct Crossing(Point At, Edge Over, Edge Under, bool OverIsHorizontal);

/// <summary>
/// Marks a drawing graph (as its <c>UserData</c>) to be laid out as a riser diagram, and carries
/// the parts of the drawing that are neither nodes nor edges. Coordinates are MSAGL's, Y up.
/// </summary>
public sealed class RiserDiagram
{
    public const double SizeTextHeight = 9;
    public const double FloorTextHeight = 11;
    /// <summary>Length of line removed around a crossing.</summary>
    public const double GapLength = 10;

    public required SystemGraph Graph { get; init; }

    /// <summary>A vertical run at equipment is drawn once it is longer than this, in feet.</summary>
    public double MinDrop { get; init; } = 3;

    /// <summary>Header branches count as equal in length within this fraction.</summary>
    public double EqualLengthTolerance { get; init; } = 0.1;

    /// <summary>The whole drawing, floor names included.</summary>
    public Rectangle Bounds { get; internal set; }
    public IReadOnlyList<FloorLine> Floors { get; internal set; } = [];
    public IReadOnlyList<LineText> Texts { get; internal set; } = [];
    public IReadOnlyList<Crossing> Crossings { get; internal set; } = [];

    public static RiserDiagram? Of(Graph graph) => graph.UserData as RiserDiagram;

    /// <summary>
    /// Whether a riser drawing would say anything: there has to be equipment to put on floors and
    /// pipe between it.
    /// </summary>
    public static bool Suits(SystemGraph graph) =>
        graph.Edges.Count > 0
        && graph.Nodes.Any(n => n.Role is NodeRole.Load)
        && graph.Nodes.Any(n => n.Role is NodeRole.HeatTransfer or NodeRole.Pump);
}
