using Autodesk.Revit.DB;
using SbPlus.Core.Editing;
using SbPlus.Core.Inspection;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.Inspection;

/// <summary>Reads flow and size along a pipe or duct run, piece by piece.</summary>
internal static class RunInspector
{
    /// <summary>Null when the model no longer matches the schematic.</summary>
    public static RunReading? Read(Document doc, IReadOnlyList<RunStop> stops, Domain domain)
    {
        var pieces = RunMeasurer.Measure(doc, stops, domain);
        if (pieces is null) return null;

        var stretches = pieces.Count > 0
            ? pieces.Select(p => Describe(doc, p, domain)).ToList()
            : AtJoint(doc, stops, domain) is { } joint ? [joint] : [];

        var length = UnitFormatUtils.Format(
            doc.GetUnits(), SpecTypeId.Length, pieces.Sum(p => p.Piece.Length), false);
        return new RunReading(stretches, stops.Count - 1, length);
    }

    private static RunStretch Describe(Document doc, MeasuredPiece piece, Domain domain)
    {
        var element = doc.GetElement(piece.ElementId);
        if (element is MEPCurve curve)
            return DescribeCurve(curve, piece, domain);

        var details = new List<InspectProperty>();
        AddParameter(details, element, domain == Domain.DomainHvac
            ? BuiltInParameter.RBS_PRESSURE_DROP
            : BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, "Pressure Drop");

        var inlet = ConnectorFlow.Physical(element, domain)
            .OrderBy(c => c.Origin.DistanceTo(piece.Start))
            .FirstOrDefault();
        return new RunStretch
        {
            Piece = piece.Piece,
            Title = TitleOf(element),
            Flow = ConnectorFlow.Format(doc, inlet is null ? null : ConnectorFlow.Of(inlet), domain),
            Details = details,
        };
    }

    private static RunStretch DescribeCurve(MEPCurve curve, MeasuredPiece piece, Domain domain)
    {
        var doc = curve.Document;
        var isDuct = domain == Domain.DomainHvac;
        var whole = curve.get_Parameter(isDuct
            ? BuiltInParameter.RBS_DUCT_FLOW_PARAM
            : BuiltInParameter.RBS_PIPE_FLOW_PARAM);
        var wholeFlow = whole is { HasValue: true } ? whole.AsDouble() : (double?)null;
        var flow = ConnectorFlow.BetweenTaps(curve, (piece.Start + piece.End) / 2, domain) ?? wholeFlow;

        var details = new List<InspectProperty>();
        var velocity = curve.get_Parameter(isDuct
            ? BuiltInParameter.RBS_VELOCITY
            : BuiltInParameter.RBS_PIPE_VELOCITY_PARAM);

        // Revit's other figures belong to the full flow of the element, so past a tap they do not apply.
        if (flow is { } here && wholeFlow is { } all && Math.Abs(here - all) > 0.005 * all)
        {
            if (velocity is { HasValue: true } && all > 0)
                details.Add(new("Velocity", UnitFormatUtils.Format(
                    doc.GetUnits(), velocity.Definition.GetDataType(), velocity.AsDouble() * here / all, false)));
            details.Add(new(isDuct ? "Flow of whole duct" : "Flow of whole pipe", ConnectorFlow.Format(doc, all, domain)!));
        }
        else
        {
            if (velocity?.AsValueString() is { } text) details.Add(new("Velocity", text));
            if (isDuct)
            {
                AddParameter(details, curve, BuiltInParameter.RBS_FRICTION, "Friction");
                AddParameter(details, curve, BuiltInParameter.RBS_VELOCITY_PRESSURE, "Velocity Pressure");
                AddParameter(details, curve, BuiltInParameter.RBS_DUCT_STATIC_PRESSURE, "Static Pressure");
                AddParameter(details, curve, BuiltInParameter.RBS_PRESSURE_DROP, "Pressure Drop");
            }
            else
            {
                AddParameter(details, curve, BuiltInParameter.RBS_PIPE_FRICTION_PARAM, "Friction");
                AddParameter(details, curve, BuiltInParameter.RBS_PIPE_STATIC_PRESSURE, "Static Pressure");
                AddParameter(details, curve, BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, "Pressure Drop");
            }
        }

        var size = curve.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString();
        return new RunStretch
        {
            Piece = piece.Piece,
            Title = TitleOf(curve),
            Flow = ConnectorFlow.Format(doc, flow, domain),
            Size = string.IsNullOrWhiteSpace(size) ? null : size,
            Details = details,
        };
    }

    /// <summary>For parts that touch without a pipe between them there is only the joint to read.</summary>
    private static RunStretch? AtJoint(Document doc, IReadOnlyList<RunStop> stops, Domain domain)
    {
        for (var i = 0; i < stops.Count - 1; i++)
        {
            if (doc.GetElement(new ElementId(stops[i].ElementId)) is not { } element
                || doc.GetElement(new ElementId(stops[i + 1].ElementId)) is not { } next) return null;

            if (ConnectorFlow.Joining(element, next, domain) is not { } joint) continue;
            return new RunStretch
            {
                Piece = new RunPiece(i, 0, false),
                Title = "Direct connection",
                Flow = ConnectorFlow.Format(doc, ConnectorFlow.Of(joint), domain),
            };
        }

        return null;
    }

    private static string TitleOf(Element element) =>
        element.Category?.Name is { } category ? $"{category}: {element.Name}" : element.Name;

    private static void AddParameter(List<InspectProperty> details, Element element, BuiltInParameter id, string label)
    {
        if (element.get_Parameter(id)?.AsValueString() is { Length: > 0 } text)
            details.Add(new(label, text));
    }
}
