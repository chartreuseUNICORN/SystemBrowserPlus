using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SbPlus.Revit.App;

[Transaction(TransactionMode.Manual)]
public class TogglePaneCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;

        if (!DockablePane.PaneIsRegistered(SystemBrowserPlusApp.PaneId))
            return Result.Failed;

        var pane = uiapp.GetDockablePane(SystemBrowserPlusApp.PaneId);
        if (pane.IsShown())
            pane.Hide();
        else
            pane.Show();

        return Result.Succeeded;
    }
}
