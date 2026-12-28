using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.Settings;
using SbPlus.Revit.UI.Controls;
using TextBox = System.Windows.Controls.TextBox;

namespace SbPlus.Revit.UI;

/// <summary>
/// The symbol window. Opened from a command with <c>ShowDialog</c>, which keeps Revit waiting; that is
/// what lets <see cref="IFamilySource"/> read families while it is open.
/// </summary>
public partial class SymbolEditorWindow : Window, ISymbolEditorDialogs
{
    private readonly SymbolEditorViewModel _viewModel;

    /// <param name="families">Null when no project is open.</param>
    public SymbolEditorWindow(SettingsStore settings, bool dark, IFamilySource? families)
    {
        InitializeComponent();
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/SbPlus.Revit;component/UI/Themes/{(dark ? "Dark" : "Light")}Theme.xaml"),
        });
        PortCanvas.Look = LinkCanvas.Look = dark ? SymbolLook.Dark : SymbolLook.Light;

        _viewModel = new SymbolEditorViewModel(settings, families, this);
        DataContext = _viewModel;
        // A menu is not part of the window it opens from, so it is given both.
        NewMenu.Resources = Resources;
        NewMenu.DataContext = _viewModel;

        // A refused value holds back only the click or key that ended the typing.
        MouseButtonEventHandler mouse = (_, _) => _viewModel.InputRefused = false;
        KeyEventHandler key = (_, _) => _viewModel.InputRefused = false;
        PreviewMouseDown += mouse;
        PreviewKeyDown += key;
        AddHandler(MouseUpEvent, mouse, handledEventsToo: true);
        AddHandler(KeyUpEvent, key, handledEventsToo: true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Dispatcher.UnhandledException += OnUnhandledException;
    }

    protected override void OnClosed(EventArgs e)
    {
        Dispatcher.UnhandledException -= OnUnhandledException;
        base.OnClosed(e);
    }

    /// <summary>
    /// Keeps the window, and the work in it, through an error in its own code. All of Revit shares this
    /// dispatcher, so errors of anything else are left alone.
    /// </summary>
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var trace = e.Exception.ToString(); // with the inner exceptions
        string[] own = ["SbPlus.Revit.UI.SymbolEditor", "SbPlus.Revit.UI.Controls.SymbolCanvas", "SbPlus.Revit.UI.Controls.SymbolPreview"];
        if (!own.Any(trace.Contains)) return;
        e.Handled = true;
        _viewModel.ShowUnexpected(e.Exception);
    }

    string? ISymbolEditorDialogs.PickPicture()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pick a picture",
            Filter = "Pictures (PNG, JPEG, BMP)|*.png;*.jpg;*.jpeg;*.bmp",
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    bool? ISymbolEditorDialogs.AskToSave(string question) =>
        MessageBox.Show(this, question, "Symbol editor", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        FinishTyping();
        if (!_viewModel.ConfirmLeave()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        var command = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.Z) => _viewModel.UndoCommand,
            (ModifierKeys.Control, Key.Y) => _viewModel.RedoCommand,
            (ModifierKeys.Control, Key.S) => _viewModel.SaveCommand,
            _ => null,
        };
        if (command is not null)
        {
            FinishTyping();
            if (!_viewModel.InputRefused && command.CanExecute(null)) command.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox)
        {
            FinishTyping();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (!_viewModel.Escape()) Close();
            e.Handled = true;
        }
    }

    /// <summary>Most fields count once they lose the focus, which a key does not take away.</summary>
    private static void FinishTyping() =>
        (Keyboard.FocusedElement as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

    private void OnNewClick(object sender, RoutedEventArgs e)
    {
        NewMenu.PlacementTarget = NewButton;
        NewMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        NewMenu.IsOpen = true;
    }

    private void OnBuiltInDoubleClick(object sender, MouseButtonEventArgs e) => _viewModel.CopyBuiltInCommand.Execute(null);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
