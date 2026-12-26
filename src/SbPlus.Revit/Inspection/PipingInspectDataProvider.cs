using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Inspection;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Inspection;

public sealed class PipingInspectDataProvider : IInspectDataProvider
{
    public Discipline Discipline => Discipline.Piping;

    public InspectData? GetInspectData(Element element, Document doc)
    {
        var cat = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return cat switch
        {
            BuiltInCategory.OST_PipeCurves or BuiltInCategory.OST_FlexPipeCurves => GetPipeData(element),
            BuiltInCategory.OST_PipeFitting => GetFittingData(element),
            _ => GetComponentData(element),
        };
    }

    public InspectData? GetInspectData(Element element, Document doc, IReadOnlyDictionary<string, object?>? metadata)
    {
        if (metadata is not null
            && metadata.TryGetValue("TapIndex", out var tapIdxObj) && tapIdxObj is int tapIndex
            && element is MEPCurve curve)
        {
            return GetPipeDataAtJunction(curve, tapIndex);
        }
        return GetInspectData(element, doc);
    }

    private static InspectData GetPipeData(Element element)
    {
        var props = new List<InspectProperty>();
        AddParam(props, element, BuiltInParameter.RBS_PIPE_FLOW_PARAM, "Flow");
        AddParam(props, element, BuiltInParameter.RBS_PIPE_VELOCITY_PARAM, "Velocity");
        AddParam(props, element, BuiltInParameter.RBS_PIPE_FRICTION_PARAM, "Friction");
        AddParam(props, element, BuiltInParameter.RBS_PIPE_STATIC_PRESSURE, "Static Pressure");
        AddParam(props, element, BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, "Pressure Drop");

        return new InspectData
        {
            Title = element.Name ?? "Pipe",
            Properties = props,
        };
    }

    private static InspectData GetFittingData(Element element)
    {
        var props = new List<InspectProperty>();
        AddParam(props, element, BuiltInParameter.RBS_PIPE_FLOW_PARAM, "Flow");
        AddParam(props, element, BuiltInParameter.RBS_PIPE_PRESSUREDROP_PARAM, "Pressure Drop");

        AddConnectorFlows(props, element);

        return new InspectData
        {
            Title = element.Name ?? "Pipe Fitting",
            Properties = props,
        };
    }

    private static InspectData GetComponentData(Element element)
    {
        var props = new List<InspectProperty>();

        AddConnectorFlows(props, element);

        if (props.Count == 0)
            AddParam(props, element, BuiltInParameter.RBS_PIPE_FLOW_PARAM, "Flow");

        return new InspectData
        {
            Title = element.Name ?? "Component",
            Properties = props,
        };
    }

    private static InspectData GetPipeDataAtJunction(MEPCurve curve, int tapIndex)
    {
        var props = new List<InspectProperty>();

        var totalFlowParam = curve.get_Parameter(BuiltInParameter.RBS_PIPE_FLOW_PARAM);
        var totalFlowInternal = totalFlowParam?.AsDouble() ?? 0.0;

        var ends = new List<Connector>();
        var taps = new List<Connector>();
        foreach (var c in ConnectorIterator.Iterate(curve.ConnectorManager?.Connectors))
        {
            if (c.Domain != Domain.DomainPiping || c.ConnectorType == ConnectorType.Logical)
                continue;
            if (c.ConnectorType == ConnectorType.End)
                ends.Add(c);
            else
                taps.Add(c);
        }

        double flowAtJunction = totalFlowInternal;
        if (ends.Count == 2 && taps.Count > 0)
        {
            var axisStart = ends[0].Origin;
            var axisVector = ends[1].Origin - axisStart;
            var axisLength = axisVector.GetLength();
            if (axisLength > 1e-9)
            {
                var axisNormalized = axisVector.Normalize();
                var ordered = taps
                    .Select(t => (Connector: t, T: (t.Origin - axisStart).DotProduct(axisNormalized) / axisLength))
                    .OrderBy(x => x.T)
                    .ToList();

                double cumulativeBranchFlow = 0.0;
                for (int i = 0; i < Math.Min(tapIndex, ordered.Count); i++)
                {
                    try { cumulativeBranchFlow += Math.Abs(ordered[i].Connector.Flow); }
                    catch { }
                }

                flowAtJunction = totalFlowInternal - cumulativeBranchFlow;
            }
        }

        var gpm = flowAtJunction * 7.48052 * 60.0;
        props.Add(new InspectProperty("Flow at Junction", NumberText.Format($"{gpm:F1}", CultureInfo.CurrentCulture), "GPM"));

        if (totalFlowParam?.AsValueString() is { } totalStr)
            props.Add(new InspectProperty("Pipe Total Flow", totalStr));

        props.Add(new InspectProperty("Tap Position", $"{tapIndex + 1} of {taps.Count}"));

        return new InspectData
        {
            Title = $"{curve.Name ?? "Pipe"} — Junction {tapIndex + 1}",
            Properties = props,
        };
    }

    private static void AddConnectorFlows(List<InspectProperty> props, Element element)
    {
        ConnectorSet? connectors = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };
        if (connectors is null) return;

        int i = 0;
        foreach (var c in ConnectorIterator.Iterate(connectors))
        {
            if (c.Domain != Domain.DomainPiping || c.ConnectorType == ConnectorType.Logical)
                continue;
            try
            {
                var gpm = c.Flow * 7.48052 * 60.0;
                props.Add(new InspectProperty($"Connector {i} Flow", NumberText.Format($"{gpm:F1}", CultureInfo.CurrentCulture), "GPM"));
            }
            catch
            {
            }
            i++;
        }
    }

    private static void AddParam(List<InspectProperty> props, Element element, BuiltInParameter bip, string label)
    {
        var param = element.get_Parameter(bip);
        if (param is null) return;
        var value = param.AsValueString();
        if (value is not null)
            props.Add(new InspectProperty(label, value));
    }
}
