using System.Reflection;
using Autodesk.Revit.UI;
using SbPlus.Revit.UI;

namespace SbPlus.Revit.App;

public class SystemBrowserPlusApp : IExternalApplication
{
    public static readonly DockablePaneId PaneId =
        new(new Guid("7358E844-AE81-48AA-87F8-99B0DF908AE1"));

    public Result OnStartup(UIControlledApplication application)
    {
        RegisterDockablePane(application);
        CreateRibbonPanel(application);
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        return Result.Succeeded;
    }

    private void RegisterDockablePane(UIControlledApplication application)
    {
        var viewModel = new SystemBrowserViewModel();
        var paneProvider = new SystemBrowserPane();
        paneProvider.Initialize(viewModel);

        if (!DockablePane.PaneIsRegistered(PaneId))
        {
            application.RegisterDockablePane(PaneId, "SystemBrowser+", paneProvider);
        }
    }

    private void CreateRibbonPanel(UIControlledApplication application)
    {
        var panel = application.CreateRibbonPanel("SystemBrowser+");
        var buttonData = new PushButtonData(
            "TogglePane",
            "SystemBrowser+",
            Assembly.GetExecutingAssembly().Location,
            typeof(TogglePaneCommand).FullName!);
        panel.AddItem(buttonData);

        var extractData = new PushButtonData(
            "ExtractSystem",
            "Extract\nSystem",
            Assembly.GetExecutingAssembly().Location,
            typeof(ExtractSystemCommand).FullName!);
        panel.AddItem(extractData);
    }
}
