using Autodesk.Revit.DB;
using SbPlus.Core.Inspection;

namespace SbPlus.Revit.Inspection;

/// <summary>Reads the flow where a branch taps a pipe or duct, which the schematic draws as a junction.</summary>
internal static class TapInspector
{
    public static InspectData Read(
        MEPCurve curve, IReadOnlyDictionary<string, object?> metadata, int tapIndex, Domain domain)
    {
        var doc = curve.Document;
        var properties = new List<InspectProperty>();
        var tapId = metadata.TryGetValue("TapConnectorId", out var id) ? id as int? : null;
        var tap = ConnectorFlow.Physical(curve, domain).FirstOrDefault(c => c.Id == tapId);

        if (tap is not null)
        {
            Add("Flow at Junction", ConnectorFlow.Format(doc, ConnectorFlow.AtTap(curve, tap, domain), domain));
            Add("Branch Flow", ConnectorFlow.Format(doc, ConnectorFlow.Of(tap), domain));
        }

        var isDuct = domain == Domain.DomainHvac;
        Add(isDuct ? "Flow of whole duct" : "Flow of whole pipe", curve.get_Parameter(isDuct
            ? BuiltInParameter.RBS_DUCT_FLOW_PARAM
            : BuiltInParameter.RBS_PIPE_FLOW_PARAM)?.AsValueString());

        if (metadata.TryGetValue("TapCount", out var count) && count is int taps)
            properties.Add(new("Tap Position", $"{tapIndex + 1} of {taps}"));

        return new InspectData
        {
            Title = $"{curve.Name} — Junction {tapIndex + 1}",
            Properties = properties,
        };

        void Add(string label, string? value)
        {
            if (value is not null) properties.Add(new(label, value));
        }
    }
}
