using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Turns a live <see cref="Connector"/> into the Revit-free <see cref="EdgeEndpoint"/> the graph
/// stores. Every read is guarded: connectors throw for a living (unsolved flow, logical
/// connectors with no geometry, elements with no system), and extraction must not fail because a
/// single fact is unavailable. Nothing here throws — an unreadable fact is simply left null (or
/// <see cref="FlowDirection.Unknown"/>), which is exactly what "we do not know" means downstream.
/// </summary>
internal static class ConnectorEndpointReader
{
    /// <summary>
    /// Reads what can be read from <paramref name="connector"/>. Returns null only when the
    /// connector itself is null or its id cannot be read at all.
    /// </summary>
    public static EdgeEndpoint? Read(Connector? connector)
    {
        if (connector is null) return null;

        int connectorId;
        try { connectorId = connector.Id; }
        catch { return null; }

        var direction = FlowDirection.Unknown;
        try
        {
            // Direction is only meaningful for piping and HVAC, and can still throw there when
            // the system's flow is unsolved.
            if (connector.Domain is Domain.DomainPiping or Domain.DomainHvac)
                direction = MapDirection(connector.Direction);
        }
        catch
        {
            // leave Unknown
        }

        Vector3? worldOrigin = null;
        Vector3? worldNormal = null;
        Vector3? localOrigin = null;
        Vector3? localNormal = null;

        try
        {
            if (connector.ConnectorType != ConnectorType.Logical)
            {
                var cs = connector.CoordinateSystem;
                var origin = connector.Origin;
                worldOrigin = ToVector(origin);
                worldNormal = ToVector(cs?.BasisZ);

                // A family instance has a placement transform, so the same connector can be
                // named in family space — the frame a symbol library's ports live in. MEPCurves
                // have no instance transform, so local values stay null for them.
                if (connector.Owner is FamilyInstance familyInstance && origin is not null && cs is not null)
                {
                    var inverse = familyInstance.GetTransform().Inverse;
                    localOrigin = ToVector(inverse.OfPoint(origin));
                    localNormal = ToVector(inverse.OfVector(cs.BasisZ));
                }
            }
        }
        catch
        {
            // Geometry unavailable on this connector; keep whatever was already captured.
        }

        return new EdgeEndpoint
        {
            ConnectorId = connectorId,
            Direction = direction,
            WorldOrigin = worldOrigin,
            WorldNormal = worldNormal,
            LocalOrigin = localOrigin,
            LocalNormal = localNormal,
        };
    }

    /// <summary>
    /// The MEP system this connector belongs to, as (element id, Revit system-type name).
    /// Both are null when the connector has no system or the read throws.
    /// </summary>
    public static (long? SystemId, string? Classification) ReadSystem(Connector? connector)
    {
        if (connector is null) return (null, null);

        try
        {
            var system = connector.MEPSystem;
            if (system is null) return (null, null);

            var classification = system switch
            {
                PipingSystem piping => SafeName(() => piping.SystemType.ToString()),
                MechanicalSystem mechanical => SafeName(() => mechanical.SystemType.ToString()),
                ElectricalSystem electrical => SafeName(() => electrical.SystemType.ToString()),
                _ => null,
            };

            return (system.Id.Value, classification);
        }
        catch
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The system a connector is made for, spelled as in <see cref="ReadSystem"/>. Null when it takes
    /// any system, as those of fittings do, or cannot be read.
    /// </summary>
    public static string? ReadOwnClassification(Connector connector)
    {
        try
        {
            var name = connector.Domain switch
            {
                Domain.DomainPiping => SystemName(connector.PipeSystemType.ToString()),
                Domain.DomainHvac => SystemName(connector.DuctSystemType.ToString()),
                Domain.DomainElectrical => SystemName(connector.ElectricalSystemType.ToString()),
                _ => null,
            };
            // Revit documents the type of an unconnected connector as undefined; the family still knows it.
            return name ?? DeclaredClassification(connector);
        }
        catch
        {
            return null;
        }
    }

    private static string? DeclaredClassification(Connector connector)
    {
        BuiltInParameter? parameter = connector.Domain switch
        {
            Domain.DomainPiping => BuiltInParameter.RBS_PIPE_CONNECTOR_SYSTEM_CLASSIFICATION_PARAM,
            Domain.DomainHvac => BuiltInParameter.RBS_DUCT_CONNECTOR_SYSTEM_CLASSIFICATION_PARAM,
            _ => null,
        };
        return parameter is { } id
            && connector.GetMEPConnectorInfo() is MEPFamilyConnectorInfo info
            && info.GetConnectorParameterValue(new ElementId(id)) is IntegerParameterValue value
                ? SystemName((MEPSystemClassification)value.Value)
                : null;
    }

    /// <summary>A family's classification, spelled as the system types that <see cref="ReadSystem"/> gives.</summary>
    internal static string? SystemName(MEPSystemClassification classification) => SystemName(classification.ToString());

    private static string? SystemName(string type) => type switch
    {
        "UndefinedSystemType" or "UndefinedSystemClassification" or "Fitting" or "Global" => null,
        // Families name these apart from the circuits they end up on.
        "DataCircuit" => nameof(ElectricalSystemType.Data),
        "PowerBalanced" or "PowerUnBalanced" => nameof(ElectricalSystemType.PowerCircuit),
        _ => type,
    };

    /// <summary>
    /// Both ends of the connection from <paramref name="here"/> to <paramref name="there"/>, tagged
    /// with the system of <paramref name="here"/>.
    /// </summary>
    public static EdgeEnds Across(Connector here, Connector? there)
    {
        var (systemId, classification) = ReadSystem(here);
        return new EdgeEnds(Read(here), Read(there), systemId, classification);
    }

    /// <summary>As <see cref="Across"/>, looking the neighbour's connector up from <paramref name="here"/>.</summary>
    public static EdgeEnds AcrossTo(Connector here, long ownerId) =>
        Across(here, TapParameterizer.FindArrivalConnectorOnNeighbor(here, ownerId));

    /// <summary>
    /// <paramref name="end"/> when that connector of a split run joins junction
    /// <paramref name="index"/> (its own tap, or the run's end beside the first or last junction);
    /// otherwise null, because the edge was attached to that junction only as a fallback.
    /// </summary>
    public static EdgeEndpoint? AtJunction(EdgeEndpoint? end, TapParameterizer.Result split, int index)
    {
        if (end is null) return null;
        var id = end.ConnectorId;
        var joins = id == split.OrderedTaps[index].TapConnector.Id
            || (index == 0 && id == split.UpstreamEnd.Id)
            || (index == split.OrderedTaps.Count - 1 && id == split.DownstreamEnd.Id);
        return joins ? end : null;
    }

    private static string? SafeName(Func<string> read)
    {
        try { return read(); }
        catch { return null; }
    }

    internal static FlowDirection MapDirection(FlowDirectionType direction) => direction switch
    {
        FlowDirectionType.In => FlowDirection.In,
        FlowDirectionType.Out => FlowDirection.Out,
        FlowDirectionType.Bidirectional => FlowDirection.Bidirectional,
        _ => FlowDirection.Unknown,
    };

    internal static Vector3? ToVector(XYZ? xyz) =>
        xyz is null ? null : new Vector3(xyz.X, xyz.Y, xyz.Z);
}
