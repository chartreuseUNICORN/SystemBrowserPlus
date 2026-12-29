using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>One connector of a family, as the symbol window lists it.</summary>
/// <param name="Id">Revit <c>Connector.Id</c>, or <see cref="UnknownId"/> when only the family itself could be read.</param>
/// <param name="Description">The connector's description in the family; may be empty.</param>
/// <param name="System">Its system classification, such as "SupplyHydronic".</param>
/// <param name="Flow">Which way it flows, seen from the component.</param>
/// <param name="Origin">Its position in the family, in feet.</param>
/// <param name="Direction">The way it faces in the family.</param>
public sealed record FamilyConnector(
    int Id, string? Description, string? System, PortFlow Flow, Vector3? Origin, Vector3? Direction)
{
    /// <summary>Links with this id find their connector by position, then by system.</summary>
    public const int UnknownId = -1;
}

/// <summary>A family as the symbol window needs it.</summary>
/// <param name="Type">The type the connectors were read from, or null when the family has none.</param>
/// <param name="PlacedCount">How many components of the family the project has.</param>
/// <param name="OutlineColor">Line colour of its category in Object Styles, "#RRGGBB".</param>
/// <param name="FillColor">Material colour of its category, "#RRGGBB".</param>
public sealed record FamilyDetails(
    string Name, string? Type, IReadOnlyList<string> Types, IReadOnlyList<FamilyConnector> Connectors,
    int PlacedCount, string? OutlineColor = null, string? FillColor = null);

/// <summary>
/// Where the symbol window gets families from. Revit implements it; the window only opens from a
/// command and blocks Revit, so these calls are always made where the Revit API may be used.
/// </summary>
public interface IFamilySource
{
    /// <summary>Names of the loaded families that have connectors, sorted.</summary>
    IReadOnlyList<string> Families { get; }

    /// <summary>Family and type of the selected component, or null.</summary>
    (string Family, string Type)? Selected { get; }

    /// <summary>Whether the project measures lengths in metric units.</summary>
    bool IsMetric { get; }

    /// <summary>Reads a family, placed or not. Null when it cannot be read; never throws.</summary>
    FamilyDetails? Read(string family, string? type = null);

    /// <summary>The text of the symbol a family type carries, or null; without a type, of the first one that carries any.</summary>
    string? ReadEmbedded(string family, string? type);

    /// <summary>
    /// Puts symbols into a family of the project, as one step to undo. No other parameter of the project's types changes.
    /// </summary>
    /// <param name="textFor">The text for a type, or null to leave that type as it is.</param>
    /// <returns>How many types carry a symbol from this now, and what the user still has to put right, or null.</returns>
    /// <exception cref="InvalidOperationException">It could not be done, and the project has not changed.</exception>
    (int Types, string? Warning) Embed(string family, Func<string, string?> textFor);
}
