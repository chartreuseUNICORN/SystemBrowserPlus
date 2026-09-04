// Theme-aware multi-select drop-down: a ComboBox-looking toggle header plus a popup
// containing "Check all listed" / "Clear" buttons and a checkbox list.
//
// Intended usage (xmlns:controls="clr-namespace:SbPlus.Revit.UI.Controls"):
//
//   <controls:MultiSelectDropDown ItemsSource="{Binding SelectionItems}"
//                                 HeaderText="{Binding SelectionSummary}"
//                                 CheckAllCommand="{Binding CheckAllListedCommand}"
//                                 ClearCommand="{Binding ClearSelectionCommand}"
//                                 MinWidth="200" Margin="0,0,4,0" />
//
// Items are expected to be SystemSelectionItemViewModel (Name, SystemTypeName, IsChecked).

using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SbPlus.Revit.UI.Controls;

public partial class MultiSelectDropDown : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable), typeof(MultiSelectDropDown),
            new PropertyMetadata(null));

    public static readonly DependencyProperty HeaderTextProperty =
        DependencyProperty.Register(
            nameof(HeaderText), typeof(string), typeof(MultiSelectDropDown),
            new PropertyMetadata("Select…"));

    public static readonly DependencyProperty CheckAllCommandProperty =
        DependencyProperty.Register(
            nameof(CheckAllCommand), typeof(ICommand), typeof(MultiSelectDropDown),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ClearCommandProperty =
        DependencyProperty.Register(
            nameof(ClearCommand), typeof(ICommand), typeof(MultiSelectDropDown),
            new PropertyMetadata(null));

    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(
            nameof(IsDropDownOpen), typeof(bool), typeof(MultiSelectDropDown),
            new FrameworkPropertyMetadata(
                false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty MaxDropDownHeightProperty =
        DependencyProperty.Register(
            nameof(MaxDropDownHeight), typeof(double), typeof(MultiSelectDropDown),
            new PropertyMetadata(320d));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string HeaderText
    {
        get => (string)GetValue(HeaderTextProperty);
        set => SetValue(HeaderTextProperty, value);
    }

    public ICommand? CheckAllCommand
    {
        get => (ICommand?)GetValue(CheckAllCommandProperty);
        set => SetValue(CheckAllCommandProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public double MaxDropDownHeight
    {
        get => (double)GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    /// <summary>When the popup is open, a click on the toggle first closes the popup
    /// (StaysOpen=False) and only then reaches the button — which would immediately
    /// re-open it. Suppress a re-open that lands right after a close.</summary>
    private DateTime _lastClosedUtc = DateTime.MinValue;

    private static readonly TimeSpan ReopenSuppressWindow = TimeSpan.FromMilliseconds(250);

    public MultiSelectDropDown()
    {
        InitializeComponent();
    }

    private void OnToggleChecked(object sender, RoutedEventArgs e)
    {
        if (DateTime.UtcNow - _lastClosedUtc < ReopenSuppressWindow)
        {
            PART_Toggle.IsChecked = false;
            return;
        }

        IsDropDownOpen = true;
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        _lastClosedUtc = DateTime.UtcNow;
        IsDropDownOpen = false;
    }

    private void OnKeyDownClose(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        IsDropDownOpen = false;
        e.Handled = true;
    }
}
