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
    private readonly AsyncRequestExternalEvent<(SymbolTarget Target, long ElementId), string?> _editSymbolEvent =
        new((app, component) =>
        {
            // The window reads families from the active model, and element ids repeat across models.
            if (app.ActiveUIDocument?.Document is not { } active || !component.Target.IsIn(active)) return ModelChanged;
            // From the model, because the name of a type is not always in the graph and either can have changed since.
            var symbol = (active.GetElement(new ElementId(component.ElementId)) as FamilyInstance)?.Symbol;
            return SymbolEditorCommand.Show(app, (symbol?.FamilyName ?? component.Target.Family, symbol?.Name))
                ? null
                : "The symbol editor is not available. Restart Revit and try again.";
        });

    private const string ModelChanged = "The symbol editor was not opened: another model is open or drawn by now. Right-click the component again.";

    /// <summary>A drawn component whose symbol can be edited, with the model that was drawn when the user pointed at it.</summary>
    public sealed record SymbolTarget(string NodeId, string Family, Document Model)
    {
        internal bool IsIn(Document? model) => Model.IsValidObject && model is { IsValidObject: true } && model.Equals(Model);
    }

    /// <summary>What <see cref="EditSymbolAsync"/> needs, or null for a component without a family. Take it when a menu opens.</summary>
    public SymbolTarget? SymbolTargetOf(string nodeId) =>
        FamilyOf(nodeId) is { } family && _sourceDocument is { IsValidObject: true } model ? new SymbolTarget(nodeId, family, model) : null;

    /// <summary>The Revit family of a drawn component, or null when it has none, such as a pipe.</summary>
    private string? FamilyOf(string nodeId) =>
        _currentGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId)?.Metadata.TryGetValue(SymbolResolver.FamilyKey, out var family) == true
            ? family as string
            : null;

    /// <summary>The symbols for a graph: with the setting on, those its families carry go before the user's own.</summary>
    private SymbolCatalog SymbolsFor(SystemGraph graph) =>
        _userSettings?.UseFamilySymbols == true ? Symbols.WithEmbedded(graph) : Symbols;

    /// <summary>How the open drawing shows a family, or null when it is not in there.</summary>
    /// <param name="model">The model the family is from. The drawing can be of another one.</param>
    /// <param name="type">Null for any type.</param>
    public DrawnFamily? DrawnSymbolOf(Document model, string family, string? type)
    {
        if (_sourceGraph is not { } graph || _settingsStore is not { } store) return null;
        if (_sourceDocument is not { IsValidObject: true } drawn || !drawn.Equals(model)) return null;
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
    public async Task EditSymbolAsync(SymbolTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsIn(_sourceDocument) || _elementIdMap?.TryGetElementId(target.NodeId, out var elementId) != true)
        {
            StatusMessage = ModelChanged;
            return;
        }

        try
        {
            if (await _editSymbolEvent.RaiseAsync((target, elementId)) is { } refused) StatusMessage = refused;
        }
        catch (Exception ex)
        {
            DebugLog.Write("ViewModel", $"EditSymbolAsync ERROR: {ex}");
            StatusMessage = $"The symbol editor could not be opened: {ex.Message}";
        }
    }
}
