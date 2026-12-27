namespace SbPlus.Core.Model;

public sealed record CriticalPathInfo
{
    public required IReadOnlyCollection<long> ElementIds { get; init; }
    public double TotalPressureLoss { get; init; }
    public IReadOnlyDictionary<long, double> ElementPressureDrops { get; init; } = new Dictionary<long, double>();
    public IReadOnlyDictionary<long, IReadOnlyCollection<int>> ElementSections { get; init; } = new Dictionary<long, IReadOnlyCollection<int>>();
}
