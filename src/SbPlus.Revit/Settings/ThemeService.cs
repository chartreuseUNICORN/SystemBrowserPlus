using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SbPlus.Core.Settings;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Settings;

public sealed class ThemeService
{
    public bool IsDarkMode { get; private set; }
    public event Action<bool>? ThemeChanged;

    public void Initialize(UIControlledApplication app)
    {
        UpdateTheme();
        app.ThemeChanged += OnRevitThemeChanged;
        DebugLog.Write("ThemeService", $"Initialized — dark mode: {IsDarkMode}");
    }

    private void UpdateTheme()
    {
        IsDarkMode = UIThemeManager.CurrentTheme == UITheme.Dark;
    }

    private void OnRevitThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        if (e.ThemeChangedType == ThemeType.UITheme)
        {
            UpdateTheme();
            DebugLog.Write("ThemeService", $"Theme changed — dark mode: {IsDarkMode}");
            ThemeChanged?.Invoke(IsDarkMode);
        }
    }

    public bool ShouldUseDarkMode(ColorSchemeMode mode) => mode switch
    {
        ColorSchemeMode.InheritFromRevit => IsDarkMode,
        ColorSchemeMode.Dark => true,
        ColorSchemeMode.Light => false,
        _ => false,
    };
}
