using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TextBox = System.Windows.Controls.TextBox;
using Visibility = System.Windows.Visibility;

namespace SbPlus.Revit.UI.Controls;

/// <summary>One or two small fields on the drawing, to type a dimension or where a line ends. Enter accepts, Esc cancels.</summary>
internal sealed class SymbolCanvasField : StackPanel
{
    private readonly TextBox _first = new() { MinWidth = 76 };
    private readonly TextBox _second = new() { MinWidth = 60, Margin = new Thickness(4, 0, 0, 0) };
    private readonly TextBlock _reason = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 240, Margin = new Thickness(6, 3, 6, 3) };
    private readonly Border _reasonBox;
    private bool _isFilling;

    public SymbolCanvasField()
    {
        Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(_second, "Angle");
        _reason.SetResourceReference(TextBlock.ForegroundProperty, "SbErrorText");
        _reasonBox = new Border { Child = _reason, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left };
        _reasonBox.SetResourceReference(Border.BackgroundProperty, "SbPanelBackground");
        _reasonBox.SetResourceReference(Border.BorderBrushProperty, "SbControlBorder");
        Children.Add(new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Children = { _first, _second } });
        Children.Add(_reasonBox);

        _first.TextChanged += (_, _) => OnTyped(isFirst: true);
        _second.TextChanged += (_, _) => OnTyped(isFirst: false);
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public event Action? Accepted;
    public event Action? Cancelled;
    /// <summary>Raised when the user changed a value.</summary>
    public event Action? Typed;

    public bool IsOpen => Visibility == Visibility.Visible;

    public string First => _first.Text;
    public string Second => _second.Text;

    /// <summary>Whether the user typed the value, so that the mouse no longer changes it.</summary>
    public bool IsFirstTyped { get; private set; }
    public bool IsSecondTyped { get; private set; }

    /// <param name="second">The second value, or null for one field.</param>
    /// <param name="typed">Whether the first value is the start of what the user types, rather than a value to replace.</param>
    public void Open(string name, string first, string? second, bool typed)
    {
        System.Windows.Automation.AutomationProperties.SetName(_first, name);
        ShowReason(null);
        Fill(first, second ?? "");
        IsFirstTyped = typed;
        IsSecondTyped = false;
        _second.Visibility = second is null ? Visibility.Collapsed : Visibility.Visible;
        Visibility = Visibility.Visible;
        UpdateLayout(); // it takes the focus only once it is there
        _first.Focus();
        if (typed) _first.CaretIndex = first.Length;
        else _first.SelectAll();
    }

    public void Close() => Visibility = Visibility.Collapsed;

    /// <summary>Shows what the mouse says in the fields the user did not type in.</summary>
    public void Fill(string first, string second)
    {
        _isFilling = true;
        if (!IsOpen || !IsFirstTyped) Put(_first, first);
        if (!IsOpen || !IsSecondTyped) Put(_second, second);
        _isFilling = false;

        static void Put(TextBox box, string text)
        {
            if (box.Text == text) return;
            var all = box.IsKeyboardFocused && box.SelectionLength == box.Text.Length;
            box.Text = text;
            if (all) box.SelectAll();
        }
    }

    public void ShowReason(string? reason)
    {
        _reason.Text = reason ?? "";
        _reasonBox.Visibility = reason is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTyped(bool isFirst)
    {
        if (_isFilling) return;
        if (isFirst) IsFirstTyped = true;
        else IsSecondTyped = true;
        ShowReason(null);
        Typed?.Invoke();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Accepted?.Invoke();
                break;
            case Key.Escape:
                Cancelled?.Invoke();
                break;
            case Key.Tab when _second.Visibility == Visibility.Visible:
                var next = _first.IsKeyboardFocused ? _second : _first;
                next.Focus();
                next.SelectAll();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
