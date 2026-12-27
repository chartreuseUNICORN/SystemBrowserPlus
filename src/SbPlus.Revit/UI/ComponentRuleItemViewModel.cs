using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SbPlus.Core.Serialization;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;

namespace SbPlus.Revit.UI;

/// <summary>One editable row of the component rules list in the settings flyout.</summary>
public sealed partial class ComponentRuleItemViewModel : ObservableObject
{
    [ObservableProperty] private string _match = "";
    [ObservableProperty] private string? _symbol;
    [ObservableProperty] private SnapMode? _snap;
    /// <summary>Text so that it can be blank, meaning "use the general run-in length".</summary>
    [ObservableProperty] private string _runIn = "";
    /// <summary>The number the row came from, so that Apply without an edit keeps every digit.</summary>
    private double? _loadedRunIn;

    /// <summary>The blank entry means "leave the symbol to the next rule".</summary>
    public IReadOnlyList<string> AvailableSymbols { get; }

    /// <param name="current">Kept in the list even when its file is missing, so that Apply does not drop it.</param>
    public ComponentRuleItemViewModel(SymbolCatalog catalog, string? current = null)
    {
        // Offer the catalog's spelling when the setting differs only in case.
        _symbol = catalog.Names.FirstOrDefault(n => n.Equals(current, StringComparison.OrdinalIgnoreCase)) ?? current;
        AvailableSymbols = _symbol is null || catalog.Contains(_symbol) ? ["", .. catalog.Names] : ["", _symbol, .. catalog.Names];
    }

    public IReadOnlyList<SnapMode?> AvailableSnapModes { get; } =
        [null, .. Enum.GetValues<SnapMode>().Select(m => (SnapMode?)m)];

    public static ComponentRuleItemViewModel From(ComponentRule rule, SymbolCatalog catalog) => new(catalog, rule.Symbol)
    {
        Match = rule.Match,
        Snap = rule.Snap,
        RunIn = TextOf(rule.RunIn),
        _loadedRunIn = rule.RunIn,
    };

    public ComponentRule ToRule() => new()
    {
        Match = Match.Trim(),
        Symbol = string.IsNullOrEmpty(Symbol) ? null : Symbol,
        Snap = Snap,
        RunIn = RunIn == TextOf(_loadedRunIn) ? _loadedRunIn
            : double.TryParse(RunIn, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : null,
    };

    private static string TextOf(double? runIn) => NumberText.Of(runIn) ?? "";
}
