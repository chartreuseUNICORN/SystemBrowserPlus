using Autodesk.Revit.DB;
#if !NETFRAMEWORK
using Nice3point.Revit.Toolkit.External;
#endif
using SbPlus.Core.Model;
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

    /// <summary>How the open drawing shows a family, or null when it is not in there.</summary>
    /// <param name="type">Null for any type.</param>
    public DrawnFamily? DrawnSymbolOf(string family, string? type)
    {
        if (_sourceGraph is not { } graph || _settingsStore is not { } store) return null;
        var nodes = graph.Nodes.Where(n => Is(n, SymbolResolver.FamilyKey, family)
            && (type is null || Is(n, SymbolResolver.FamilyTypeKey, type))).ToList();
        if (nodes.Count == 0) return null;

        // Some fittings of a family can be folded into a line while others stay, such as a tee with a plugged end.
        var folded = _currentGraph?.Edges.SelectMany(e => e.InlineComponents).Select(c => c.Id).ToHashSet() ?? [];
        var visible = nodes.FirstOrDefault(n => !folded.Contains(n.Id));
        var symbol = SymbolResolver.Resolve(visible ?? nodes[0], store.Current.GetDiscipline(graph.Discipline), store.Symbols).Symbol;
        return new DrawnFamily(symbol, IsFolded: visible is null);

        static bool Is(SysNode node, string key, string value) =>
            node.Metadata.TryGetValue(key, out var found) && value.Equals(found as string, StringComparison.OrdinalIgnoreCase);
    }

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
