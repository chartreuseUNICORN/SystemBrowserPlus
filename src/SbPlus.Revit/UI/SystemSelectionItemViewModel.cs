using CommunityToolkit.Mvvm.ComponentModel;
using SbPlus.Core.Model;

namespace SbPlus.Revit.UI;

/// <summary>One checkable row in the multi-select systems drop-down.</summary>
public sealed partial class SystemSelectionItemViewModel : ObservableObject
{
    private bool _suppress;

    public SystemSelectionItemViewModel(SystemInfo system)
    {
        System = system;
    }

    public SystemInfo System { get; }

    public string Name => System.Name;

    public string SystemTypeName => System.SystemTypeName;

    [ObservableProperty] private bool _isChecked;

    /// <summary>Raised when the user toggles the checkbox. Not raised by
    /// <see cref="SetCheckedSilently"/>, so the owning view-model can mirror model state
    /// back onto the item without re-entering its own selection logic.</summary>
    public Action<SystemSelectionItemViewModel>? CheckedChanged { get; set; }

    partial void OnIsCheckedChanged(bool value)
    {
        if (_suppress) return;
        CheckedChanged?.Invoke(this);
    }

    /// <summary>Updates <see cref="IsChecked"/> (and notifies the UI) without firing
    /// <see cref="CheckedChanged"/>.</summary>
    public void SetCheckedSilently(bool value)
    {
        if (IsChecked == value) return;
        _suppress = true;
        try
        {
            IsChecked = value;
        }
        finally
        {
            _suppress = false;
        }
    }
}
