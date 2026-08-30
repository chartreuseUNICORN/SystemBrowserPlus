using Autodesk.Revit.DB;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Revit's <see cref="ConnectorSet"/> implements only the non-generic <see cref="System.Collections.IEnumerable"/>.
/// This helper provides a typed enumeration over it.
/// </summary>
internal static class ConnectorIterator
{
    public static IEnumerable<Connector> Iterate(ConnectorSet? connectors)
    {
        if (connectors == null)
        {
            yield break;
        }

        foreach (Connector c in connectors)
        {
            yield return c;
        }
    }
}
