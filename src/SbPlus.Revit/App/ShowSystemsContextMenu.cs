#if REVIT2025_OR_GREATER
using System.Reflection;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.UI;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.App;

/// <summary>
/// Adds <see cref="ShowSelectedSystemsCommand"/> to Revit's right-click menu, only when the selection has a
/// system. The API for this menu starts with Revit 2025.
/// </summary>
internal sealed class ShowSystemsContextMenu : IContextMenuCreator
{
    private UIApplication? _app;

    public static void Register(UIControlledApplication application)
    {
        var menu = new ShowSystemsContextMenu();

        // Revit does not pass the application when it builds the menu.
        application.ControlledApplication.ApplicationInitialized += (sender, _) =>
        {
            if (sender is Application app)
                menu._app = new UIApplication(app);
        };

        application.RegisterContextMenu(typeof(SystemBrowserPlusApp).FullName!, menu);
    }

    /// <summary>Revit calls this on every right-click in a view or in the Project Browser.</summary>
    public void BuildContextMenu(ContextMenu menu)
    {
        try
        {
            if (_app is not null && !SelectedSystems.Any(_app.ActiveUIDocument)) return;

            var item = new CommandMenuItem(
                ShowSelectedSystemsCommand.Title,
                typeof(ShowSelectedSystemsCommand).FullName!,
                Assembly.GetExecutingAssembly().Location);
            // Greys the item out in case the selection could not be read here.
            item.SetAvailabilityClassName(typeof(SelectionHasSystem).FullName!);
            menu.AddItem(item);
        }
        catch (Exception ex)
        {
            // Revit's own menu must still open.
            DebugLog.Write("App", $"BuildContextMenu ERROR: {ex}");
        }
    }
}
#endif
