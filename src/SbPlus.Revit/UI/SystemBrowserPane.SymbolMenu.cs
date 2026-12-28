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
        if (_viewModel?.FamilyOf(node.Id) is not { } family) return;
        e.Handled = true;

        // An underscore in a menu header would become an access key.
        var edit = new MenuItem { Header = $"Edit symbol of {family.Replace("_", "__")}..." };
        edit.Click += (_, _) => _ = _viewModel.EditSymbolAsync(node.Id);
        var menu = new ContextMenu { PlacementTarget = GraphPanel, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(edit);
        menu.IsOpen = true;
    }
}
