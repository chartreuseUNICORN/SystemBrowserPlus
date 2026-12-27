using CommunityToolkit.Mvvm.ComponentModel;
using SbPlus.Core.Layout;

namespace SbPlus.Revit.UI;

public sealed partial class CategorySettingsItemViewModel : ObservableObject
{
    [ObservableProperty] private string _categoryName = "";
    [ObservableProperty] private SymbolShape? _selectedShape;
    [ObservableProperty] private string? _labelFormat;
    [ObservableProperty] private string? _inspectFormat;

    public List<SymbolShape?> AvailableShapes { get; } =
    [
        null,
        SymbolShape.Box,
        SymbolShape.RoundedBox,
        SymbolShape.Ellipse,
    ];

    [ObservableProperty] private string? _defaultLabelPattern;
    [ObservableProperty] private string? _defaultInspectPattern;
    [ObservableProperty] private bool _isLabelFormatValid = true;
    [ObservableProperty] private bool _isInspectFormatValid = true;
    [ObservableProperty] private string? _labelFormatError;
    [ObservableProperty] private string? _inspectFormatError;

    /// <summary>Parameter names present on this category's elements (instance + type),
    /// fetched from the live model. Null until the fetch completes — validation is
    /// skipped (permissive) until then so a slow fetch doesn't flash false errors.</summary>
    private IReadOnlyCollection<string>? _availableParams;
    public IReadOnlyCollection<string>? AvailableParams
    {
        get => _availableParams;
        set
        {
            _availableParams = value;
            Revalidate();
        }
    }

    partial void OnLabelFormatChanged(string? value) => Revalidate();

    partial void OnInspectFormatChanged(string? value) => Revalidate();

    private void Revalidate()
    {
        (IsLabelFormatValid, LabelFormatError) = Validate(LabelFormat);
        (IsInspectFormatValid, InspectFormatError) = Validate(InspectFormat);
    }

    private (bool Valid, string? Error) Validate(string? format)
    {
        if (format is null || string.IsNullOrWhiteSpace(format)) return (true, null);
        var errors = LabelResolver.ValidateFormat(format, _availableParams);
        return errors.Count == 0
            ? (true, null)
            : (false, $"Unknown: {string.Join(", ", errors)}");
    }
}
