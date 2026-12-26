namespace SbPlus.Core.Model;

/// <summary>
/// The connector at one end of a <see cref="SysEdge"/>: which connector on the owning
/// element the edge attaches to, how it flows, and where it sits.
///
/// Identity is (owning element, <see cref="ConnectorId"/>) — the element is the node the
/// endpoint belongs to, so only the connector id is stored here. Connector ids are unique
/// within one element's connector manager, not across the model.
///
/// All values are recorded at extraction time and never recomputed by Core.
/// </summary>
public sealed record EdgeEndpoint
{
    /// <summary>Revit <c>Connector.Id</c>, unique within the owning element's connector manager.</summary>
    public required int ConnectorId { get; init; }

    /// <summary>
    /// Connector flow direction. <see cref="FlowDirection.Unknown"/> when the domain has no
    /// flow direction or Revit threw reading it (unsolved flow).
    /// </summary>
    public FlowDirection Direction { get; init; } = FlowDirection.Unknown;

    /// <summary>Connector origin in Revit project internal coordinates (feet). Null for logical connectors.</summary>
    public Vector3? WorldOrigin { get; init; }

    /// <summary>
    /// Outward normal of the connector in Revit project internal coordinates (unit length,
    /// Revit's <c>Connector.CoordinateSystem.BasisZ</c>). Null for logical connectors.
    /// </summary>
    public Vector3? WorldNormal { get; init; }

    /// <summary>
    /// Connector origin expressed in the owning family instance's own coordinate system (feet),
    /// i.e. the world origin pushed through the instance transform's inverse. Null when the
    /// owner is an <c>MEPCurve</c> (no instance transform) or the connector is logical.
    /// </summary>
    public Vector3? LocalOrigin { get; init; }

    /// <summary>
    /// Outward normal in the owning family instance's own coordinate system. This is the value a
    /// symbol library uses to name a port ("suction is -X in family space"), because it is
    /// invariant under placement, rotation and mirroring. Null for <c>MEPCurve</c> owners and
    /// logical connectors.
    /// </summary>
    public Vector3? LocalNormal { get; init; }
}
