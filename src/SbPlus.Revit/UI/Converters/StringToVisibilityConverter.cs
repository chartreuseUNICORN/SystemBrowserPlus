using System.Globalization;
using System.Windows.Data;

namespace SbPlus.Revit.UI.Converters;

/// <summary>Null/empty string → Collapsed; any other string → Visible. Used to show
/// validation error text only when there is an error message to display.</summary>
public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
