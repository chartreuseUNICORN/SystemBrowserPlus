using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using SbPlus.Core.Inspection;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Inspection;

/// <summary>A panel and something it feeds. <paramref name="CircuitId"/> is only known for power circuits.</summary>
public sealed record CircuitLine(long? CircuitId, long PanelId, long LoadId);

/// <summary>Reads load, current and voltage of the circuits behind a line of the one-line.</summary>
internal static class CircuitInspector
{
    private const int MostListed = 8;

    public static InspectData? Read(Document doc, IReadOnlyList<CircuitLine> lines)
    {
        var circuits = lines.SelectMany(line => CircuitsOf(doc, line)).DistinctBy(c => c.Id.Value).ToList();
        return circuits.Count switch
        {
            0 => null,
            1 => Describe(circuits[0]),
            _ => DescribeAll(doc, circuits),
        };
    }

    private static IEnumerable<ElectricalSystem> CircuitsOf(Document doc, CircuitLine line)
    {
        if (line.CircuitId is { } id)
            return doc.GetElement(new ElementId(id)) is ElectricalSystem known ? [known] : [];

        // A circuit without a panel is drawn as a node of its own.
        if (doc.GetElement(new ElementId(line.PanelId)) is ElectricalSystem unassigned)
            return [unassigned];

        return (doc.GetElement(new ElementId(line.LoadId)) as FamilyInstance)?.MEPModel?.GetElectricalSystems()
            ?.Where(c => c.BaseEquipment?.Id.Value == line.PanelId) ?? [];
    }

    private static InspectData Describe(ElectricalSystem circuit)
    {
        var properties = new List<InspectProperty>();
        Add("Load Name", BuiltInParameter.RBS_ELEC_CIRCUIT_NAME);
        Add("Panel", BuiltInParameter.RBS_ELEC_CIRCUIT_PANEL_PARAM);
        Add("Apparent Current", BuiltInParameter.RBS_ELEC_APPARENT_CURRENT_PARAM);
        Add("True Current", BuiltInParameter.RBS_ELEC_TRUE_CURRENT_PARAM);
        Add("Apparent Load", BuiltInParameter.RBS_ELEC_APPARENT_LOAD);
        Add("True Load", BuiltInParameter.RBS_ELEC_TRUE_LOAD);
        Add("Power Factor", BuiltInParameter.RBS_ELEC_POWER_FACTOR);
        Add("Voltage", BuiltInParameter.RBS_ELEC_VOLTAGE);
        Add("Voltage Drop", BuiltInParameter.RBS_ELEC_VOLTAGE_DROP_PARAM);
        Add("Poles", BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES);
        Add("Rating", BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM);
        Add("Frame", BuiltInParameter.RBS_ELEC_CIRCUIT_FRAME_PARAM);
        if (ElectricalExtractor.WireSizeOf(circuit) is { } wireSize)
            properties.Add(new("Wire Size", wireSize));
        Add("Length", BuiltInParameter.RBS_ELEC_CIRCUIT_LENGTH_PARAM);

        return new InspectData { Title = TitleOf(circuit), Properties = properties };

        void Add(string label, BuiltInParameter id)
        {
            if (TextOf(circuit, id) is { } text)
                properties.Add(new(label, text));
        }
    }

    private static InspectData DescribeAll(Document doc, List<ElectricalSystem> circuits)
    {
        var properties = new List<InspectProperty>();
        var loads = circuits
            .Select(c => c.get_Parameter(BuiltInParameter.RBS_ELEC_APPARENT_LOAD))
            .Where(p => p is { HasValue: true })
            .Select(p => p!.AsDouble())
            .ToList();
        if (loads.Count > 0)
            properties.Add(new("Sum of apparent loads",
                UnitFormatUtils.Format(doc.GetUnits(), SpecTypeId.ApparentPower, loads.Sum(), false)));

        foreach (var circuit in circuits.Take(MostListed))
        {
            var parts = new[]
            {
                TextOf(circuit, BuiltInParameter.RBS_ELEC_APPARENT_CURRENT_PARAM),
                TextOf(circuit, BuiltInParameter.RBS_ELEC_APPARENT_LOAD),
                TextOf(circuit, BuiltInParameter.RBS_ELEC_CIRCUIT_NAME),
            };
            properties.Add(new(TitleOf(circuit), string.Join(", ", parts.Where(p => p is not null))));
        }

        if (circuits.Count > MostListed)
            properties.Add(new("Not listed", $"{circuits.Count - MostListed} more"));

        return new InspectData { Title = $"{circuits.Count} circuits", Properties = properties };
    }

    private static string TitleOf(ElectricalSystem circuit)
    {
        var number = TextOf(circuit, BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER);
        var title = number is null ? circuit.Name : $"Circuit {number}";
        try
        {
            return circuit.SystemType == ElectricalSystemType.PowerCircuit ? title : $"{title} ({circuit.SystemType})";
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return title;
        }
    }

    private static string? TextOf(Element element, BuiltInParameter id)
    {
        var parameter = element.get_Parameter(id);
        var text = parameter?.AsValueString() ?? parameter?.AsString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
