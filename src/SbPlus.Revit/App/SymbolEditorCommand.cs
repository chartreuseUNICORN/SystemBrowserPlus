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
        if (SystemBrowserPlusApp.Settings is not { } settings || SystemBrowserPlusApp.Theme is not { } theme)
        {
            message = "SystemBrowser+ did not start. Restart Revit and try again.";
            return Result.Failed;
        }

        var app = commandData.Application;
        // The family editor has nothing to place a family in, and no systems to draw.
        var families = app.ActiveUIDocument is { Document.IsFamilyDocument: false } uidoc ? new Sync.FamilySource(uidoc) : null;
        var window = new SymbolEditorWindow(settings, theme.ShouldUseDarkMode(settings.Current.ColorScheme), families);
        _ = new WindowInteropHelper(window) { Owner = app.MainWindowHandle };
        window.ShowDialog();
        return Result.Succeeded;
    }
}

/// <summary>Keeps a button enabled when no document is open, which Revit does only for a button with a class like this.</summary>
public class AlwaysAvailable : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}
