using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;

namespace SbPlus.Revit.UI;

/// <summary>One editable row of the component rules list in the settings flyout.</summary>
public sealed partial class ComponentRuleItemViewModel : ObservableObject
{
    [ObservableProperty] private string _match = "";
    [ObservableProperty] private SymbolKind? _symbol;
    [ObservableProperty] private SnapMode? _snap;
    /// <summary>Text so that it can be blank, meaning "use the general run-in length".</summary>
    [ObservableProperty] private string _runIn = "";

    public IReadOnlyList<SymbolKind?> AvailableSymbols { get; } =
        [null, .. Enum.GetValues<SymbolKind>().Select(k => (SymbolKind?)k)];

    public IReadOnlyList<SnapMode?> AvailableSnapModes { get; } =
        [null, .. Enum.GetValues<SnapMode>().Select(m => (SnapMode?)m)];

    public static ComponentRuleItemViewModel From(ComponentRule rule) => new()
    {
        Match = rule.Match,
        Symbol = rule.Symbol,
        Snap = rule.Snap,
        RunIn = rule.RunIn?.ToString(CultureInfo.CurrentCulture) ?? "",
    };

    public ComponentRule ToRule() => new()
    {
        Match = Match.Trim(),
        Symbol = Symbol,
        Snap = Snap,
        RunIn = double.TryParse(RunIn, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : null,
    };
}
