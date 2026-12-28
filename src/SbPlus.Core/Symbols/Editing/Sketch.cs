namespace SbPlus.Core.Symbols.Editing;

/// <summary>A place on the drawing, in drawing coordinates: 96 units are one inch on paper, Y points down.</summary>
public readonly record struct SketchPoint(double X, double Y);

/// <summary>
/// One thing on the drawing that can be selected. The id stays the same through every change and through undo,
/// until another symbol is opened.
/// </summary>
public abstract record SketchShape(int Id)
{
    /// <summary>Its line as path data in drawing coordinates, to mark it on the screen; empty for text.</summary>
    public abstract string Data { get; }
}

public sealed record SketchLine(int Id, SketchPoint Start, SketchPoint End) : SketchShape(Id)
{
    public override string Data => throw new NotImplementedException();
}

/// <summary>A part of a circle, or of an ellipse when a symbol was stretched. The numbers are those of an SVG arc.</summary>
public sealed record SketchArc(
    int Id, SketchPoint Start, SketchPoint End, double RadiusX, double RadiusY, double Rotation, bool IsLarge, bool IsClockwise) : SketchShape(Id)
{
    public override string Data => throw new NotImplementedException();
}

public sealed record SketchCircle(int Id, SketchPoint Center, double Radius) : SketchShape(Id)
{
    public override string Data => throw new NotImplementedException();
}

/// <summary>Upright text centred on a point. {Mark} in it stands for a parameter of the component, of its instance or else its type.</summary>
public sealed record SketchText(int Id, SketchPoint At, string Format, double Size) : SketchShape(Id)
{
    public override string Data => "";
}

public enum GripKind { Start, End, Middle, Center, Quadrant }

/// <summary>A handle of a selected shape.</summary>
/// <param name="Index">Which one, where a shape has several of a kind.</param>
public readonly record struct SketchGrip(int Shape, GripKind Kind, int Index, SketchPoint At);

public enum SnapKind { None, Grid, End, Middle, Center, Quadrant, Intersection, Perpendicular, Tangent, OnLine, Angle }

/// <summary>What to snap to.</summary>
/// <param name="Reach">How far a snap reaches, in units.</param>
/// <param name="From">Where the line being drawn starts, for angles, perpendiculars and tangents.</param>
/// <param name="Except">Shapes that are being moved.</param>
/// <param name="Grid">Distance between grid points, or 0 for none.</param>
/// <param name="AngleStep">Angles a line snaps to, in degrees, or 0 for none.</param>
/// <param name="Points">Whether to snap to ends, middles, centres and the like.</param>
public sealed record SnapOptions(
    double Reach, SketchPoint? From = null, IReadOnlyList<int>? Except = null, double Grid = 0, double AngleStep = 15, bool Points = true);

/// <summary>Where a click lands and why.</summary>
/// <param name="GuideFrom">Other end of a dotted line that shows why, or null.</param>
public readonly record struct SnapPoint(SketchPoint At, SnapKind Kind, SketchPoint? GuideFrom = null);

public enum DimensionKind
{
    Length,
    /// <summary>In degrees: of a line from the horizontal, counterclockwise on screen, or between two lines.</summary>
    Angle,
    Radius,
    /// <summary>Between two shapes, or from a shape to the edge of the drawing, measured square.</summary>
    Distance,
    /// <summary>Of the whole drawing.</summary>
    Width,
    Height,
}

/// <summary>A measurement to show beside the drawing, and to change by typing another value.</summary>
/// <param name="Value">In units, or degrees.</param>
/// <param name="From">What is measured from here ...</param>
/// <param name="To">... to here. For an angle, points on its two legs.</param>
/// <param name="Center">Corner of an angle or centre of a radius; null for others.</param>
/// <param name="Shapes">The shapes that change with it.</param>
/// <param name="Reference">The shape it is measured to, or null.</param>
public sealed record SketchDimension(
    DimensionKind Kind, double Value, SketchPoint From, SketchPoint To, SketchPoint? Center, IReadOnlyList<int> Shapes, int? Reference = null);

/// <summary>Moves shapes once so that they line up. The first one that was selected stays where it is.</summary>
public enum AlignKind { Horizontal, Vertical, Parallel, Perpendicular, EqualLength, Tangent, Join }
