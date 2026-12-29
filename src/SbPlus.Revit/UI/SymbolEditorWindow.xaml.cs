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
    /// <param name="open">Family and type to open; without it those of the selected component.</param>
    /// <param name="drawnSymbol">How the open drawing shows a family and type, or null.</param>
    public SymbolEditorWindow(SettingsStore settings, bool dark, IFamilySource? families, (string Family, string? Type)? open = null,
        Func<string, string?, DrawnFamily?>? drawnSymbol = null)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/SbPlus.Revit;component/UI/Themes/{(dark ? "Dark" : "Light")}Theme.xaml"),
        });
        PortCanvas.Look = LinkCanvas.Look = PickerPreview.Look = EmptyPreview.Look = dark ? SymbolLook.Dark : SymbolLook.Light;

        _viewModel = new SymbolEditorViewModel(settings, families, this, open, drawnSymbol);
        DataContext = _viewModel;
        // A menu is not part of the window it opens from, so it is given both.
        foreach (var menu in new[] { NewMenu, LibraryMenu, ParameterMenu })
        {
            menu.Resources = Resources;
            menu.DataContext = _viewModel;
        }

        foreach (var parameter in _viewModel.TextParameters)
        {
            var item = new MenuItem { Header = parameter };
            item.Click += (_, _) => InsertParameter(parameter);
            ParameterMenu.Items.Add(item);
        }

        PortCanvas.TextEditRequested += EditText;
        Loaded += (_, _) => ShowPickedFamily();

        // A refused value holds back only the click or key that ended the typing.
        MouseButtonEventHandler mouse = (_, _) => _viewModel.InputRefused = false;
        KeyEventHandler key = (_, _) => _viewModel.InputRefused = false;
        PreviewMouseDown += mouse;
        PreviewKeyDown += key;
        AddHandler(MouseUpEvent, mouse, handledEventsToo: true);
        AddHandler(KeyUpEvent, key, handledEventsToo: true);
    }

    /// <summary>Whether a symbol was saved into a family of the project.</summary>
    internal bool HasChangedFamilies => _viewModel.HasChangedFamilies;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        SymbolEditorCaption.Color(this);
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
        string[] own = ["SbPlus.Revit.UI.SymbolEditor", "SbPlus.Revit.UI.Controls.SymbolCanvas", "SbPlus.Revit.UI.Controls.SymbolPreview",
            "SbPlus.Revit.UI.PortItem", "SbPlus.Revit.UI.ConnectorItem", "SbPlus.Revit.UI.FamilyItem"];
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

    bool ISymbolEditorDialogs.Confirm(string question) =>
        MessageBox.Show(this, question, "Symbol editor", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Clicks on the title bar are not mouse events of the window, so an earlier refusal would still count.
        _viewModel.InputRefused = false;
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
        else if (e.Key == Key.Enter && _viewModel.IsPicking && _viewModel.AcceptPickCommand.CanExecute(null))
        {
            _viewModel.AcceptPickCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox)
        {
            FinishTyping();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            // On the drawing Esc is pressed often, once too many as well, so there it does not close the window.
            if (!_viewModel.Escape() && Keyboard.FocusedElement != PortCanvas) Close();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && ToolFor(e.Key) is { } tool && CanSwitchTool)
        {
            _viewModel.SetToolCommand.Execute(tool);
            e.Handled = true;
        }
    }

    private static EditTool? ToolFor(Key key) => key switch
    {
        Key.S => EditTool.Select,
        Key.L => EditTool.Line,
        Key.A => EditTool.Arc,
        Key.C => EditTool.Circle,
        Key.F => EditTool.Fill,
        Key.T => EditTool.Text,
        Key.P => EditTool.Port,
        _ => null,
    };

    /// <summary>Whether a letter is for the drawing, rather than for a field or a list that is searched by typing.</summary>
    private bool CanSwitchTool => _viewModel is { Tab: 0, IsEmpty: false, IsPicking: false }
        && Keyboard.FocusedElement is not (TextBox or ListBox or ListBoxItem or ComboBox or ComboBoxItem or MenuItem or System.Windows.Controls.ContextMenu);

    /// <summary>Most fields count once they lose the focus, which a key does not take away.</summary>
    private void FinishTyping()
    {
        PortCanvas.FinishField();
        (Keyboard.FocusedElement as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void OnNewClick(object sender, RoutedEventArgs e) => OpenMenu((Button)sender);

    private void OnParameterClick(object sender, RoutedEventArgs e) => OpenMenu(ParameterButton);

    private static void OpenMenu(Button button)
    {
        button.ContextMenu!.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    /// <summary>Puts a parameter where the caret was in the text.</summary>
    private void InsertParameter(string name)
    {
        TextField.SelectedText = $"{{{name}}}";
        TextField.CaretIndex = TextField.SelectionStart + TextField.SelectionLength;
        TextField.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    /// <summary>Goes to the field of the selected text, once it shows.</summary>
    private void EditText() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        TextField.Focus();
        TextField.SelectAll();
    });

    private void OnFitClick(object sender, RoutedEventArgs e) => PortCanvas.Fit();

    private void OnFamilyChanged(object sender, SelectionChangedEventArgs e) => ShowPickedFamily();

    private void ShowPickedFamily()
    {
        if (FamilyList.SelectedItem is { } family) FamilyList.ScrollIntoView(family);
    }

    private void OnPickerShown(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!PickerList.IsVisible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (PickerList.SelectedItem is { } name) PickerList.ScrollIntoView(name);
            PickerList.Focus();
        });
    }

    private void OnPickDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The scroll bar is part of the list too.
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(PickerList, source) is ListBoxItem)
            _viewModel.AcceptPickCommand.Execute(null);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
