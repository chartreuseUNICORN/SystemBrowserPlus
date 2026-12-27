using SbPlus.Core.Model;

namespace SbPlus.Core.Selection;

/// <summary>
/// Result of a single <see cref="SystemSelectionSet.Toggle"/> call.
/// <paramref name="PreviousDiscipline"/> is the discipline of the set *before* the toggle
/// (null when the set was empty), regardless of whether anything changed.
/// </summary>
public readonly record struct SelectionChange(
    bool Changed,
    bool NowChecked,
    bool ClearedOtherDiscipline,
    Discipline? PreviousDiscipline);

/// <summary>
/// Holds the multi-select state for the system picker: which systems are checked, which
/// <see cref="SystemInfo.SystemTypeName"/> filter is applied, and the derived lists the UI binds to.
/// Checked systems persist across filter changes. The set is always single-discipline.
/// Revit-free, notification-free: the ViewModel wraps this and raises its own change events.
/// </summary>
public sealed class SystemSelectionSet
{
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    private readonly Dictionary<long, SystemInfo> _byId = new();
    private readonly HashSet<long> _checked = new();

    private List<SystemInfo> _ordered = new();
    private List<string> _availableTypes = new();
    private string? _typeFilter;

    private List<SystemInfo>? _listedCache;
    private List<SystemInfo>? _checkedCache;

    public SystemSelectionSet(IReadOnlyList<SystemInfo> systems) => ReplaceSystems(systems);

    /// <summary>
    /// Replaces the catalogue (e.g. document reload). Checked ids that no longer exist are dropped;
    /// <see cref="TypeFilter"/> is kept when the type still exists, otherwise reset to null.
    /// </summary>
    public void ReplaceSystems(IReadOnlyList<SystemInfo> systems)
    {
        ArgumentNullException.ThrowIfNull(systems);

        _byId.Clear();
        foreach (var s in systems)
            _byId[s.SystemId] = s;

        _ordered = _byId.Values
            .OrderBy(s => s.Name, NameComparer)
            .ThenBy(s => s.SystemId)
            .ToList();

        _availableTypes = _ordered
            .Select(s => s.SystemTypeName)
            .Distinct(NameComparer)
            .OrderBy(t => t, NameComparer)
            .ToList();

        _checked.RemoveWhere(id => !_byId.ContainsKey(id));

        if (_typeFilter is not null && !_ordered.Any(s => string.Equals(s.SystemTypeName, _typeFilter, StringComparison.Ordinal)))
            _typeFilter = null;

        InvalidateListed();
        InvalidateChecked();
    }

    /// <summary>Exact <see cref="SystemInfo.SystemTypeName"/> to list; null lists everything.</summary>
    public string? TypeFilter
    {
        get => _typeFilter;
        set
        {
            if (string.Equals(_typeFilter, value, StringComparison.Ordinal)) return;
            _typeFilter = value;
            InvalidateListed();
        }
    }

    /// <summary>Distinct system type names, ordered <see cref="StringComparer.OrdinalIgnoreCase"/>.</summary>
    public IReadOnlyList<string> AvailableTypes => _availableTypes;

    /// <summary>Systems matching <see cref="TypeFilter"/>, ordered by Name (OrdinalIgnoreCase, SystemId tiebreak).</summary>
    public IReadOnlyList<SystemInfo> Listed => _listedCache ??= BuildListed();

    public IReadOnlyCollection<long> CheckedIds => _checked;

    /// <summary>Checked systems ordered by Name, regardless of the current filter.</summary>
    public IReadOnlyList<SystemInfo> CheckedSystems => _checkedCache ??= BuildChecked();

    /// <summary>Discipline of the checked set; null when nothing is checked.</summary>
    public Discipline? Discipline =>
        _checked.Count == 0 ? null : CheckedSystems[0].Discipline;

    public bool IsChecked(long systemId) => _checked.Contains(systemId);

    /// <summary>
    /// Toggles one system. The set is single-discipline: checking a system whose discipline differs
    /// from the current one clears the set first. An unknown id is a no-op.
    /// </summary>
    public SelectionChange Toggle(long systemId)
    {
        var previous = Discipline;

        if (!_byId.TryGetValue(systemId, out var system))
            return new SelectionChange(false, false, false, previous);

        if (_checked.Remove(systemId))
        {
            InvalidateChecked();
            return new SelectionChange(true, false, false, previous);
        }

        var cleared = false;
        if (previous is not null && previous.Value != system.Discipline)
        {
            _checked.Clear();
            cleared = true;
        }

        _checked.Add(systemId);
        InvalidateChecked();
        return new SelectionChange(true, true, cleared, previous);
    }

    /// <summary>
    /// Checks every <see cref="Listed"/> system of a single target discipline and returns how many
    /// were newly checked. The target is the current set's discipline when at least one listed system
    /// shares it; otherwise it is the first listed system's discipline, and a set of another
    /// discipline is cleared first.
    /// </summary>
    public int CheckAllListed()
    {
        var listed = Listed;
        if (listed.Count == 0) return 0;

        var current = Discipline;
        var target = listed[0].Discipline;
        if (current is not null && listed.Any(s => s.Discipline == current.Value))
        {
            target = current.Value;
        }
        else if (current is not null)
        {
            _checked.Clear();
        }

        var added = 0;
        foreach (var s in listed)
        {
            if (s.Discipline != target) continue;
            if (_checked.Add(s.SystemId)) added++;
        }

        InvalidateChecked();
        return added;
    }

    /// <summary>
    /// Checks exactly the given systems and returns how many there are. Unknown ids are skipped, and so are
    /// systems of another discipline than the first. When none is left, the set stays as it was.
    /// When <see cref="TypeFilter"/> would hide all of them, it moves to the type of the first.
    /// </summary>
    public int CheckOnly(IEnumerable<long> systemIds)
    {
        ArgumentNullException.ThrowIfNull(systemIds);

        var systems = new List<SystemInfo>();
        foreach (var id in systemIds.Distinct())
        {
            if (_byId.TryGetValue(id, out var system) && (systems.Count == 0 || system.Discipline == systems[0].Discipline))
                systems.Add(system);
        }

        if (systems.Count == 0) return 0;

        _checked.Clear();
        foreach (var system in systems)
            _checked.Add(system.SystemId);
        InvalidateChecked();

        if (!Listed.Any(s => _checked.Contains(s.SystemId)))
            TypeFilter = systems[0].SystemTypeName;

        return systems.Count;
    }

    public void Clear()
    {
        if (_checked.Count == 0) return;
        _checked.Clear();
        InvalidateChecked();
    }

    /// <summary>
    /// Header text for the picker: "No systems selected"; otherwise up to three checked-and-listed
    /// names joined with ", " (plus ", +N more"), then " (+H not listed)" for checked systems hidden
    /// by the current <see cref="TypeFilter"/>.
    /// </summary>
    public string Summary
    {
        get
        {
            var checkedSystems = CheckedSystems;
            if (checkedSystems.Count == 0) return "No systems selected";

            var listedIds = new HashSet<long>(Listed.Select(s => s.SystemId));
            var visible = checkedSystems.Where(s => listedIds.Contains(s.SystemId)).ToList();
            var hidden = checkedSystems.Count - visible.Count;

            if (visible.Count == 0)
                return hidden == 1 ? "1 system selected" : $"{hidden} systems selected";

            var head = string.Join(", ", visible.Take(3).Select(s => s.Name));
            if (visible.Count > 3)
                head += $", +{visible.Count - 3} more";
            if (hidden > 0)
                head += $" (+{hidden} not listed)";
            return head;
        }
    }

    private List<SystemInfo> BuildListed() =>
        _typeFilter is null
            ? _ordered
            : _ordered.Where(s => string.Equals(s.SystemTypeName, _typeFilter, StringComparison.Ordinal)).ToList();

    private List<SystemInfo> BuildChecked() =>
        _ordered.Where(s => _checked.Contains(s.SystemId)).ToList();

    private void InvalidateListed() => _listedCache = null;

    private void InvalidateChecked() => _checkedCache = null;
}
