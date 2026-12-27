using SbPlus.Core.Model;

namespace SbPlus.Core.Selection;

/// <summary>A system one selected element belongs to. For electrical the id is that of the panel.</summary>
public readonly record struct SystemMembership(long SystemId, Discipline Discipline);

/// <summary>
/// The systems to show for a selection in the model. One drawing holds one discipline, so an air handler
/// with ducts, pipes and a circuit needs a choice.
/// </summary>
/// <param name="LeftOut">The other disciplines in the selection, which are not shown.</param>
public sealed record SystemChoice(
    IReadOnlyList<long> SystemIds, Discipline Discipline, IReadOnlyList<Discipline> LeftOut)
{
    /// <summary>Decides between disciplines with equally many selected elements.</summary>
    private static readonly Discipline[] Preference = [Discipline.Duct, Discipline.Piping, Discipline.Electrical];

    /// <summary>
    /// Takes the discipline that most of the selected elements belong to, with all of its systems.
    /// Returns null when no element belongs to a system.
    /// </summary>
    /// <param name="elements">The systems of each selected element.</param>
    public static SystemChoice? From(IEnumerable<IReadOnlyCollection<SystemMembership>> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);

        var votes = new Dictionary<Discipline, int>();
        var systems = new List<SystemMembership>();
        foreach (var memberships in elements)
        {
            systems.AddRange(memberships);
            foreach (var discipline in memberships.Select(m => m.Discipline).Distinct())
            {
                votes.TryGetValue(discipline, out var count);
                votes[discipline] = count + 1;
            }
        }

        if (votes.Count == 0) return null;

        var ranked = votes.Keys
            .OrderByDescending(d => votes[d])
            .ThenBy(d => Array.IndexOf(Preference, d))
            .ToList();
        var ids = systems.Where(m => m.Discipline == ranked[0]).Select(m => m.SystemId).Distinct().ToList();
        return new SystemChoice(ids, ranked[0], ranked.Skip(1).ToList());
    }
}
