using Autodesk.Revit.DB;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Reads the flow direction across a connection from Revit's connector directions, expressed
/// relative to walking from the element that owns <c>here</c> to its neighbour.
/// </summary>
internal static class FlowReader
{
    public static FlowSense Across(Connector here, Connector there)
    {
        var fromHere = Read(here);
        var fromThere = EdgeFlow.Invert(Read(there));

        if (fromHere == FlowSense.Unknown) return fromThere;
        if (fromThere == FlowSense.Unknown) return fromHere;
        // The two sides contradict each other: leave it to FlowInference.
        return fromHere == fromThere ? fromHere : FlowSense.Unknown;
    }

    /// <summary>As <see cref="Across"/>, looking the neighbour's connector up from <paramref name="here"/>.</summary>
    public static FlowSense AcrossTo(Connector here, long ownerId)
    {
        var there = TapParameterizer.FindArrivalConnectorOnNeighbor(here, ownerId);
        return there is null ? Read(here) : Across(here, there);
    }

    /// <summary>Out of the owner = Forward, into it = Reverse.</summary>
    private static FlowSense Read(Connector connector)
    {
        try
        {
            return connector.Direction switch
            {
                FlowDirectionType.Out => FlowSense.Forward,
                FlowDirectionType.In => FlowSense.Reverse,
                _ => FlowSense.Unknown,
            };
        }
        catch
        {
            // Direction can throw on connectors whose flow is unsolved.
            return FlowSense.Unknown;
        }
    }
}
