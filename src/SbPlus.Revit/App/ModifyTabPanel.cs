using System.Reflection;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Autodesk.Windows;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.App;

/// <summary>
/// Puts <see cref="ShowSelectedSystemsCommand"/> and <see cref="SymbolEditorCommand"/> on the Modify tab. For a selection Revit renames that tab to
/// "Modify | Duct Systems" and the like and adds panels of its own, so the panel shows there too.
/// </summary>
/// <remarks>
/// The Revit API adds panels only to the Add-Ins and Analyze tabs. So the panel is made there, and then moved
/// with the ribbon library Revit itself uses, which Autodesk does not support. The buttons stay normal
/// external commands. When the move fails, the panel stays on the Add-Ins tab.
/// </remarks>
internal static class ModifyTabPanel
{
    private const string PanelName = "SystemBrowser+ Selection";
    private const string ModifyTabId = "Modify";
    private const string SystemsButton = "ShowSelectedSystems";
    private const string SymbolButton = "EditSelectedSymbol";

    private static Autodesk.Windows.RibbonPanel? _panel;
    private static bool _selectionHasSystem, _selectionHasFamily;

    public static void Create(UIControlledApplication application)
    {
        var icon = new BitmapImage(
            new Uri("pack://application:,,,/SbPlus.Revit;component/Resources/icon-systembrowser.png"));

        var symbolIcon = new BitmapImage(
            new Uri("pack://application:,,,/SbPlus.Revit;component/Resources/icon-symboleditor.png"));

        var ours = application.CreateRibbonPanel(PanelName);
        ours.AddItem(new PushButtonData(
            SystemsButton,
            "Show in\nSystemBrowser+",
            Assembly.GetExecutingAssembly().Location,
            typeof(ShowSelectedSystemsCommand).FullName!)
        {
            LargeImage = icon,
            Image = icon,
            ToolTip = "Shows the systems of the selected elements in the SystemBrowser+ panel.",
            AvailabilityClassName = typeof(SelectionHasSystem).FullName!,
        });
        ours.AddItem(new PushButtonData(
            SymbolButton,
            "Symbol\nEditor",
            Assembly.GetExecutingAssembly().Location,
            typeof(SymbolEditorCommand).FullName!)
        {
            LargeImage = symbolIcon,
            Image = symbolIcon,
            ToolTip = "Shows the schematic symbol of the selected component's family, to change it or draw a new one.",
            AvailabilityClassName = typeof(SelectionHasFamily).FullName!,
        });

        // The ribbon is complete only then.
        application.ControlledApplication.ApplicationInitialized += (_, _) => Move();
        application.SelectionChanged += OnSelectionChanged;
    }

    private static void Move()
    {
        try
        {
            var tabs = ComponentManager.Ribbon.Tabs;
            var modify = tabs.FirstOrDefault(tab => tab.Id == ModifyTabId);
            var from = tabs.FirstOrDefault(tab => tab.Panels.Any(IsOurs));
            if (modify is null || from is null)
            {
                DebugLog.Write("App", $"ModifyTabPanel: not moved, Modify tab found={modify is not null}, panel found={from is not null}");
                return;
            }

            var panel = from.Panels.First(IsOurs);
            modify.Panels.Add(panel);
            from.Panels.Remove(panel);
            _panel = panel;
            UpdateVisibility();

            // Revit can show our panel again when it changes the tab for a selection, and may do so after the
            // selection event.
            modify.Panels.CollectionChanged += (_, _) => UpdateVisibilityLater();
            modify.PropertyChanged += (_, _) => UpdateVisibilityLater();
            DebugLog.Write("App", "ModifyTabPanel: moved to the Modify tab");
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"ModifyTabPanel ERROR: {ex}");
        }
    }

    /// <summary>Revit's ids look like "CustomCtrl_%tab%panel".</summary>
    private static bool IsOurs(Autodesk.Windows.RibbonPanel panel) =>
        panel.Source?.Id?.EndsWith("%" + PanelName, StringComparison.Ordinal) == true;

    /// <summary>Shows each button only while it has something to do for the selection.</summary>
    private static void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            var hasSystem = SelectedSystems.Any(e.GetDocument(), e.GetSelectedElements());
            if (hasSystem != _selectionHasSystem)
                DebugLog.Write("App", $"ModifyTabPanel: selection has a system={hasSystem}");
            _selectionHasSystem = hasSystem;
            _selectionHasFamily = SelectedSystems.FirstFamily(e.GetDocument(), e.GetSelectedElements()) is not null;
            UpdateVisibility();
            UpdateVisibilityLater();
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"SelectionChanged ERROR: {ex}");
        }
    }

    /// <summary>Must not call the Revit API: the ribbon's own events also lead here.</summary>
    private static void UpdateVisibility()
    {
        if (_panel is null) return;
        Set(_panel.IsVisible, _selectionHasSystem || _selectionHasFamily, visible => _panel.IsVisible = visible);
        foreach (var item in _panel.Source.Items)
        {
            if (Is(item, SystemsButton)) Set(item.IsVisible, _selectionHasSystem, visible => item.IsVisible = visible);
            else if (Is(item, SymbolButton)) Set(item.IsVisible, _selectionHasFamily, visible => item.IsVisible = visible);
        }

        static bool Is(Autodesk.Windows.RibbonItem item, string button) =>
            item.Id?.EndsWith("%" + button, StringComparison.Ordinal) == true;

        // Setting the same value would raise the events that lead here.
        static void Set(bool now, bool visible, Action<bool> set)
        {
            if (now != visible) set(visible);
        }
    }

    private static void UpdateVisibilityLater() =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, UpdateVisibility);
}
