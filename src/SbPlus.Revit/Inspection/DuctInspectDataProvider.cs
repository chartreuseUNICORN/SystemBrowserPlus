using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using SbPlus.Core.Inspection;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Inspection;

public sealed class DuctInspectDataProvider : IInspectDataProvider
{
    public Discipline Discipline => Discipline.Duct;

    public InspectData? GetInspectData(Element element, Document doc)
    {
        var cat = element.Category?.BuiltInCategory ?? BuiltInCategory.INVALID;
        return cat switch
        {
            BuiltInCategory.OST_DuctCurves or BuiltInCategory.OST_FlexDuctCurves => GetDuctData(element),
            BuiltInCategory.OST_DuctFitting => GetFittingData(element),
            _ => GetComponentData(element),
        };
    }

    public InspectData? GetInspectData(Element element, Document doc, IReadOnlyDictionary<string, object?>? metadata)
    {
        if (metadata is not null
            && metadata.TryGetValue("TapIndex", out var tapIdxObj) && tapIdxObj is int tapIndex
            && element is MEPCurve curve)
        {
            return TapInspector.Read(curve, metadata, tapIndex, Domain.DomainHvac);
        }
        return GetInspectData(element, doc);
    }

    private static InspectData GetDuctData(Element element)
    {
        var props = new List<InspectProperty>();
        AddParam(props, element, BuiltInParameter.RBS_DUCT_FLOW_PARAM, "Flow");
        AddParam(props, element, BuiltInParameter.RBS_VELOCITY, "Velocity");
        AddParam(props, element, BuiltInParameter.RBS_VELOCITY_PRESSURE, "Velocity Pressure");
        AddParam(props, element, BuiltInParameter.RBS_DUCT_STATIC_PRESSURE, "Static Pressure");

        return new InspectData
        {
            Title = element.Name ?? "Duct",
            Properties = props,
        };
    }

    private static InspectData GetFittingData(Element element)
    {
        var props = new List<InspectProperty>();
        AddParam(props, element, BuiltInParameter.RBS_DUCT_FLOW_PARAM, "Flow");
        AddParam(props, element, BuiltInParameter.RBS_PRESSURE_DROP, "Pressure Drop");

        AddConnectorFlows(props, element);

        return new InspectData
        {
            Title = element.Name ?? "Duct Fitting",
            Properties = props,
        };
    }

    private static InspectData GetComponentData(Element element)
    {
        var props = new List<InspectProperty>();

        AddConnectorFlows(props, element);

        if (props.Count == 0)
            AddParam(props, element, BuiltInParameter.RBS_DUCT_FLOW_PARAM, "Flow");

        return new InspectData
        {
            Title = element.Name ?? "Component",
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
            if (c.Domain != Domain.DomainHvac || c.ConnectorType == ConnectorType.Logical)
                continue;
            try
            {
                var cfm = c.Flow * 60.0;
                props.Add(new InspectProperty($"Connector {i} Flow", NumberText.Format($"{cfm:F1}", CultureInfo.CurrentCulture), "CFM"));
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
