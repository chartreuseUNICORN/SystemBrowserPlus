using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Msagl.Drawing;

namespace SbPlus.Revit.UI;

/// <summary>A right-click on a drawn component leads to the symbol of its family.</summary>
public partial class SystemBrowserPane
{
    private void ListenForSymbolMenu() => GraphPanel.PreviewMouseRightButtonUp += OnSymbolMenu;

    private void OnSymbolMenu(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || _viewer?.ObjectUnderMouseCursor?.DrawingObject is not Node node) return;
        if (EditSymbolItem(node.Id) is not { } edit) return;
        e.Handled = true;

        var menu = new ContextMenu { PlacementTarget = GraphPanel, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(edit);
        menu.IsOpen = true;
    }

    /// <summary>The menu entry that opens the symbol of a component, or null for what is no family.</summary>
    private MenuItem? EditSymbolItem(string nodeId)
    {
        if (_viewModel is not { } viewModel || viewModel.SymbolTargetOf(nodeId) is not { } target) return null;
        // An underscore in a menu header would become an access key.
        var edit = new MenuItem { Header = $"Edit symbol of {target.Family.Replace("_", "__")}..." };
        edit.Click += (_, _) => _ = viewModel.EditSymbolAsync(target);
        return edit;
    }
}
