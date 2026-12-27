using System.Text.Json.Serialization;

namespace SbPlus.Core.Model;

/// <summary>
/// A point or direction in Revit project internal coordinates (feet), or in an element's
/// own coordinate system — which one is stated by the property carrying it (see
/// <see cref="EdgeEndpoint"/>). Pure data: Core does no geometry with it.
/// </summary>
[method: JsonConstructor]
public readonly record struct Vector3(double X, double Y, double Z);
