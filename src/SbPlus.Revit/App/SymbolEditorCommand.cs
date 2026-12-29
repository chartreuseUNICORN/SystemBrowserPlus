using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SbPlus.Revit.UI;

namespace SbPlus.Revit.App;

/// <summary>
/// Opens the symbol window. It is modal, so everything it asks of <see cref="Sync.FamilySource"/> runs inside this
/// command. Manual, because reading an unplaced family needs a transaction (always rolled back), and because
/// Revit does not start a read-only command without a document.
/// </summary>
[Transaction(TransactionMode.Manual)]
public class SymbolEditorCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        if (Show(commandData.Application)) return Result.Succeeded;
        message = "SystemBrowser+ did not start. Restart Revit and try again.";
        return Result.Failed;
    }

    /// <summary>Returns when the user closes the window. Call it only while Revit calls the add-in.</summary>
    /// <param name="open">Family and type to open; without it those of the selected component.</param>
    /// <returns>False when the add-in did not start.</returns>
    internal static bool Show(UIApplication app, (string Family, string? Type)? open = null)
    {
        if (SystemBrowserPlusApp.Settings is not { } settings || SystemBrowserPlusApp.Theme is not { } theme)
            return false;

        // The family editor has nothing to place a family in, and no systems to draw.
        var families = app.ActiveUIDocument is { Document.IsFamilyDocument: false } uidoc ? new Sync.FamilySource(uidoc) : null;
        // A pipe or duct component first. The other one can be electrical: it has no connectors to link, but can have a symbol.
        if (open is null && families is not null)
            open = families.Selected ?? Sync.SelectedSystems.FirstFamily(app.ActiveUIDocument!.Document, app.ActiveUIDocument.Selection.GetElementIds());
        var window = new SymbolEditorWindow(settings, theme.ShouldUseDarkMode(settings.Current.ColorScheme), families, open,
            SystemBrowserPlusApp.ViewModel is { } pane && app.ActiveUIDocument?.Document is { } model
                ? (family, type) => pane.DrawnSymbolOf(model, family, type)
                : null);
        _ = new WindowInteropHelper(window) { Owner = app.MainWindowHandle };
        window.ShowDialog();
        // What a family carries is read with the systems.
        if (window.HasChangedFamilies) SystemBrowserPlusApp.ViewModel?.RefreshCommand.Execute(null);
        return true;
    }
}

/// <summary>Enables the button on the Modify tab only while a component that a schematic can draw is selected.</summary>
public class SelectionHasFamily : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        try
        {
            return applicationData.ActiveUIDocument is { } uidoc
                && Sync.SelectedSystems.FirstFamily(uidoc.Document, uidoc.Selection.GetElementIds()) is not null;
        }
        catch (Exception ex)
        {
            DebugLog.Write("App", $"IsCommandAvailable ERROR: {ex}");
            return false;
        }
    }
}

/// <summary>Keeps a button enabled when no document is open, which Revit does only for a button with a class like this.</summary>
public class AlwaysAvailable : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}
