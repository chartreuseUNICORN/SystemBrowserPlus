using Autodesk.Revit.DB;
#if !NETFRAMEWORK
using Nice3point.Revit.Toolkit.External;
#endif
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;

namespace SbPlus.Revit.UI;

/// <summary>Opening the symbol window for a component of the drawing.</summary>
public sealed partial class SystemBrowserViewModel
{
    // The window is modal, so everything it does with the model happens inside this event.
    private readonly AsyncRequestExternalEvent<(long ElementId, string Family), bool> _editSymbolEvent =
        new((app, component) =>
        {
            // From the model, because the name of a type is not always in the graph and either can have changed since.
            var symbol = (app.ActiveUIDocument?.Document.GetElement(new ElementId(component.ElementId)) as FamilyInstance)?.Symbol;
            return SymbolEditorCommand.Show(app, (symbol?.FamilyName ?? component.Family, symbol?.Name));
        });

    /// <summary>The Revit family of a drawn component, or null when it has none, such as a pipe.</summary>
    public string? FamilyOf(string nodeId) =>
        _currentGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId)?.Metadata.TryGetValue(SymbolResolver.FamilyKey, out var family) == true
            ? family as string
            : null;

    /// <summary>Opens the symbol window for the family of a drawn component.</summary>
    public async Task EditSymbolAsync(string nodeId)
    {
        if (FamilyOf(nodeId) is not { } family || _elementIdMap?.TryGetElementId(nodeId, out var elementId) != true) return;
        try
        {
            if (!await _editSymbolEvent.RaiseAsync((elementId, family)))
                StatusMessage = "The symbol editor is not available. Restart Revit and try again.";
        }
        catch (Exception ex)
        {
            DebugLog.Write("ViewModel", $"EditSymbolAsync ERROR: {ex}");
            StatusMessage = $"The symbol editor could not be opened: {ex.Message}";
        }
    }
}
