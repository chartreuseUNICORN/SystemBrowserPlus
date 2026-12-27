using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.App;

/// <summary>Opens the pane with the systems of the selected elements.</summary>
[Transaction(TransactionMode.ReadOnly)]
public class ShowSelectedSystemsCommand : IExternalCommand
{
    public const string Title = "Show in SystemBrowser+";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var app = commandData.Application;
        if (app.ActiveUIDocument is not { } uidoc) return Result.Cancelled;

        if (SystemBrowserPlusApp.ViewModel is not { } viewModel || !DockablePane.PaneIsRegistered(SystemBrowserPlusApp.PaneId))
        {
            message = "The SystemBrowser+ panel is not available. Restart Revit and try again.";
            return Result.Failed;
        }

        if (SelectedSystems.Read(uidoc) is not { } systems)
        {
            message = "The selected elements do not belong to a duct, piping or electrical system.";
            return Result.Failed;
        }

        app.GetDockablePane(SystemBrowserPlusApp.PaneId).Show();
        _ = viewModel.ShowSystemsAsync(systems);
        return Result.Succeeded;
    }
}

/// <summary>Enables the command only while the selection has a system.</summary>
public class SelectionHasSystem : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        try
        {
            return SelectedSystems.Any(applicationData.ActiveUIDocument);
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"IsCommandAvailable ERROR: {ex}");
            return false;
        }
    }
}
