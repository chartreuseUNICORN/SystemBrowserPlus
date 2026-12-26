using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Riser;

namespace SbPlus.Revit.Extraction;

/// <summary>Reads what the riser layout needs to know: side, levels, lengths, heights, sizes and flows.</summary>
internal static class PipeFacts
{
    /// <summary>Whether a system carries supply or return, or null when nothing says so.</summary>
    public static string? SideOf(PipingSystem system)
    {
        switch (system.SystemType)
        {
            case PipeSystemType.SupplyHydronic: return PipeData.Supply;
            case PipeSystemType.ReturnHydronic: return PipeData.Return;
        }

        // Condenser water and the like have no classification of their own, but are named for it.
        var name = system.Document.GetElement(system.GetTypeId())?.Name ?? system.Name ?? "";
        if (name.Contains("return", StringComparison.OrdinalIgnoreCase)) return PipeData.Return;
        return name.Contains("supply", StringComparison.OrdinalIgnoreCase) ? PipeData.Supply : null;
    }

    /// <summary>Facts about a pipe, scaled to the given part of its length.</summary>
    public static Dictionary<string, object?> OfPipe(MEPCurve pipe, double fraction = 1)
    {
        var facts = new Dictionary<string, object?>();
        if ((pipe.Location as LocationCurve)?.Curve is { IsBound: true } curve)
        {
            var (start, end) = (curve.GetEndPoint(0), curve.GetEndPoint(1));
            facts[PipeData.Length] = curve.Length * fraction;
            facts[PipeData.Rise] = Math.Abs(end.Z - start.Z) * fraction;
            facts[PipeData.Z] = (start.Z + end.Z) / 2;
        }

        var size = pipe.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString()?.Replace("ø", "").Trim();
        if (!string.IsNullOrEmpty(size)) facts[PipeData.Size] = size;
        return facts;
    }

    /// <summary>Adds level, connection height and flow of a piece of equipment.</summary>
    public static void AddEquipment(Dictionary<string, object?> metadata, FamilyInstance equipment, long systemId)
    {
        var heights = new List<double>();
        double flow = 0;
        foreach (var connector in ConnectorIterator.Iterate(equipment.MEPModel?.ConnectorManager?.Connectors))
        {
            if (connector.Domain != Domain.DomainPiping || connector.ConnectorType == ConnectorType.Logical) continue;
            // Coil drains and condenser water connect elsewhere and would give the wrong figures.
            if (connector.MEPSystem?.Id.Value != systemId) continue;
            heights.Add(connector.Origin.Z);
            flow = Math.Max(flow, FlowOf(connector));
        }

        double? z = heights.Count > 0 ? heights.Average() : (equipment.Location as LocationPoint)?.Point.Z;
        if (z is not null) metadata[PipeData.Z] = z;

        if (LevelOf(equipment, z) is { } level)
        {
            metadata[PipeData.Level] = level.Name;
            metadata[PipeData.LevelElevation] = level.ProjectElevation;
        }

        if (flow > 0)
            metadata[PipeData.Flow] = UnitFormatUtils.Format(equipment.Document.GetUnits(), SpecTypeId.Flow, flow, false);
    }

    private static double FlowOf(Connector connector)
    {
        try
        {
            return connector.Flow;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Not every connector carries a flow.
            return 0;
        }
    }

    private static Level? LevelOf(FamilyInstance equipment, double? z)
    {
        var doc = equipment.Document;
        foreach (var id in new[]
                 {
                     equipment.LevelId,
                     equipment.get_Parameter(BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM)?.AsElementId(),
                     equipment.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM)?.AsElementId(),
                 })
        {
            if (id is not null && doc.GetElement(id) is Level level) return level;
        }

        // Equipment placed on a face or a work plane has no level: take the floor it stands above.
        if (z is null) return null;
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(Level)).Cast<Level>()
            .Where(l => l.ProjectElevation <= z + 0.1).MaxBy(l => l.ProjectElevation);
    }
}
