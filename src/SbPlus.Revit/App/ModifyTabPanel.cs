#if !REVIT2025_OR_GREATER
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Autodesk.Windows;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.App;

/// <summary>
/// Puts <see cref="ShowSelectedSystemsCommand"/> on the Modify tab, for Revit 2024, which has no API for the
/// right-click menu. Revit shows the panels of that tab in every "Modify | ..." tab too.
/// </summary>
/// <remarks>
/// The Revit API adds panels only to the Add-Ins and Analyze tabs. So the panel is made there, and then moved
/// with the ribbon library Revit itself uses, which Autodesk does not support. The button stays a normal
/// external command. When the move fails, the panel stays on the Add-Ins tab.
/// </remarks>
internal static class ModifyTabPanel
{
    private const string PanelName = "SystemBrowser+ Selection";
    private const string ModifyTabId = "Modify";

    private static Autodesk.Windows.RibbonPanel? _panel;

    public static void Create(UIControlledApplication application)
    {
        var icon = new BitmapImage(
            new Uri("pack://application:,,,/SbPlus.Revit;component/Resources/icon-systembrowser.png"));

        application.CreateRibbonPanel(PanelName).AddItem(new PushButtonData(
            "ShowSelectedSystems",
            "Show in\nSystemBrowser+",
            Assembly.GetExecutingAssembly().Location,
            typeof(ShowSelectedSystemsCommand).FullName!)
        {
            LargeImage = icon,
            Image = icon,
            ToolTip = "Shows the systems of the selected elements in the SystemBrowser+ panel.",
            AvailabilityClassName = typeof(SelectionHasSystem).FullName!,
        });

        // The ribbon is complete only then.
        application.ControlledApplication.ApplicationInitialized += (_, _) =>
        {
            if (Move()) application.SelectionChanged += OnSelectionChanged;
        };
    }

    private static bool Move()
    {
        try
        {
            var tabs = ComponentManager.Ribbon.Tabs;
            var modify = tabs.FirstOrDefault(tab => tab.Id == ModifyTabId);
            var from = tabs.FirstOrDefault(tab => tab.Panels.Any(IsOurs));
            if (modify is null || from is null)
            {
                DebugLog.Write("App", $"ModifyTabPanel: not moved, Modify tab found={modify is not null}, panel found={from is not null}");
                return false;
            }

            var panel = from.Panels.First(IsOurs);
            modify.Panels.Add(panel);
            from.Panels.Remove(panel);
            panel.IsVisible = false;
            _panel = panel;
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"ModifyTabPanel ERROR: {ex}");
            return false;
        }
    }

    /// <summary>Revit's ids look like "CustomCtrl_%tab%panel".</summary>
    private static bool IsOurs(Autodesk.Windows.RibbonPanel panel) =>
        panel.Source?.Id?.EndsWith("%" + PanelName, StringComparison.Ordinal) == true;

    /// <summary>Shows the panel only while the selection has a system.</summary>
    private static void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            var visible = SelectedSystems.Any(e.GetDocument(), e.GetSelectedElements());
            if (_panel is not null && _panel.IsVisible != visible)
                _panel.IsVisible = visible;
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"SelectionChanged ERROR: {ex}");
        }
    }
}
#endif
