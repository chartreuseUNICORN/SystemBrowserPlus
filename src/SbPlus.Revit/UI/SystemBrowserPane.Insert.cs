using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.UI;

/// <summary>Changing the model from the drawing while the Edit list is open: dragging a component in from
/// the list, and moving, swapping or removing one that is drawn.</summary>
public partial class SystemBrowserPane
{
    /// <summary>How close to a line, in screen pixels, a drop has to be.</summary>
    private const double DropReach = 14;

    /// <summary>How far, in screen pixels, a drawn component has to be taken before it counts as moved.
    /// More than the hand slips in a click, and more than <see cref="DropReach"/>.</summary>
    private const double ShortestMove = 24;

    /// <summary>The model that was drawn when the drag began; see <see cref="SystemBrowserViewModel.DrawnModel"/>.</summary>
    private Autodesk.Revit.DB.Document? _dragModel;

    private System.Windows.Point? _dragStart;
    private InsertableType? _dragType;

    private System.Windows.Point? _componentDragStart;
    private string? _draggedComponent;

    /// <summary>A drawn component on its way to another spot.</summary>
    /// <param name="From">Where it was picked up, in the panel.</param>
    private sealed record DrawnComponent(string NodeId, System.Windows.Point From);

    /// <summary>What lies under the pointer: a drawn line, a pipe that is drawn as a node, or a component.</summary>
    private sealed record DropSpot(EdgeHit? Edge, Node? Pipe, Node? Component, System.Windows.Point Screen);

    // ---- components in the drawing -------------------------------------------------------------

    private void ListenForEdits()
    {
        GraphPanel.PreviewMouseLeftButtonDown += OnDrawnComponentDown;
        GraphPanel.PreviewMouseMove += OnDrawnComponentMove;
        GraphPanel.PreviewMouseLeftButtonUp += OnDrawnComponentUp;
        GraphPanel.PreviewMouseRightButtonDown += (_, e) => e.Handled = EditableAt(e) is not null;
        GraphPanel.PreviewMouseRightButtonUp += OnDrawnComponentMenu;
    }

    // The viewer must not see this press, or it would drag the symbol around in the drawing.
    private void OnDrawnComponentDown(object sender, MouseButtonEventArgs e)
    {
        _draggedComponent = _viewModel?.IsInspectMode == true ? null : EditableAt(e)?.Id;
        _componentDragStart = _draggedComponent is null ? null : e.GetPosition(GraphPanel);
        _dragModel = _viewModel?.DrawnModel;
        e.Handled = _draggedComponent is not null;
    }

    private void OnDrawnComponentMove(object sender, MouseEventArgs e)
    {
        if (_componentDragStart is not { } start || _draggedComponent is not { } id) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _componentDragStart = null; // released outside the panel
            return;
        }

        e.Handled = true;
        if ((e.GetPosition(GraphPanel) - start).Length < ShortestMove) return;
        _componentDragStart = null;
        Drag(GraphPanel, new DrawnComponent(id, start), DragDropEffects.Move);
    }

    // Runs after the click handler, so a press without a drag still selects the component.
    private void OnDrawnComponentUp(object sender, MouseButtonEventArgs e)
    {
        if (_componentDragStart is null) return;
        _componentDragStart = null;
        e.Handled = true;
    }

    private void OnDrawnComponentMenu(object sender, MouseButtonEventArgs e)
    {
        if (EditableAt(e) is not { } node) return;
        e.Handled = true;

        var model = _viewModel!.DrawnModel;
        var remove = new MenuItem { Header = $"Remove {MenuText(_viewModel!.ComponentName(node.Id))} from the model" };
        remove.Click += (_, _) => _ = _viewModel!.RemoveComponentAsync(model, node.Id);
        var menu = new ContextMenu { PlacementTarget = GraphPanel, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        if (EditSymbolItem(node.Id) is { } edit)
        {
            menu.Items.Add(edit);
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(remove);
        menu.IsOpen = true;

        // An underscore in a menu header would become an access key.
        static string MenuText(string name) => name.Replace("_", "__");
    }

    private Node? EditableAt(MouseEventArgs e) =>
        GraphCanvas() is { } canvas ? EditableAt(e.GetPosition(canvas)) : null;

    private Node? EditableAt(System.Windows.Point at)
    {
        if (_viewModel is not { IsInsertOpen: true } || _viewer?.Graph is not { } graph) return null;
        var point = new Microsoft.Msagl.Core.Geometry.Point(at.X, at.Y);
        return graph.Nodes.FirstOrDefault(n =>
            n.GeometryNode?.BoundingBox.Contains(point) == true && _viewModel.CanEditComponent(n.Id));
    }

    private static bool IsDrag(Vector moved) =>
        Math.Abs(moved.X) >= SystemParameters.MinimumHorizontalDragDistance
        || Math.Abs(moved.Y) >= SystemParameters.MinimumVerticalDragDistance;

    /// <summary>Returns when the drag has ended, wherever that was.</summary>
    private void Drag(DependencyObject from, object what, DragDropEffects effect)
    {
        try
        {
            DragDrop.DoDragDrop(from, new DataObject(what.GetType(), what), effect);
        }
        catch (Exception ex)
        {
            DebugLog.Write("Insert", $"Drag failed: {ex}");
        }
        finally
        {
            DropMarker.Visibility = System.Windows.Visibility.Collapsed;
        }
    }

    // ---- the list ------------------------------------------------------------------------------

    private void OnComponentMouseDown(object sender, MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(ComponentList, (DependencyObject)e.OriginalSource) as ListBoxItem;
        _dragType = item?.DataContext as InsertableType;
        _dragStart = _dragType is null ? null : e.GetPosition(ComponentList);
        _dragModel = _viewModel?.DrawnModel;
    }

    private void OnComponentMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragType is not { } type || e.LeftButton != MouseButtonState.Pressed) return;

        if (!IsDrag(e.GetPosition(ComponentList) - start)) return;

        _dragStart = null;
        Drag(ComponentList, type, DragDropEffects.Copy);
    }

    // ---- dropping ------------------------------------------------------------------------------

    /// <summary>Where a drawn component can go: not onto another, and not back near where it came from,
    /// which is how to call a move off.</summary>
    private DropSpot? FindMoveSpot(DragEventArgs e, DrawnComponent moved) =>
        (e.GetPosition(GraphPanel) - moved.From).Length >= ShortestMove && FindDropSpot(e) is { Component: null } spot
            ? spot
            : null;

    private void OnComponentDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var isNew = e.Data.GetDataPresent(typeof(InsertableType));
        var spot = isNew ? FindDropSpot(e)
            : e.Data.GetData(typeof(DrawnComponent)) is DrawnComponent moved ? FindMoveSpot(e, moved)
            : null;
        e.Effects = spot is null ? DragDropEffects.None : isNew ? DragDropEffects.Copy : DragDropEffects.Move;

        if (spot is null)
        {
            DropMarker.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(DropMarker, spot.Screen.X - DropMarker.Width / 2);
        Canvas.SetTop(DropMarker, spot.Screen.Y - DropMarker.Height / 2);
        DropMarker.Visibility = System.Windows.Visibility.Visible;
    }

    private void OnComponentDragLeave(object sender, DragEventArgs e) =>
        DropMarker.Visibility = System.Windows.Visibility.Collapsed;

    private void OnComponentDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        DropMarker.Visibility = System.Windows.Visibility.Collapsed;
        if (_viewModel is not { } viewModel) return;
        var model = _dragModel;
        var moved = e.Data.GetData(typeof(DrawnComponent)) as DrawnComponent;
        if ((moved is null ? FindDropSpot(e) : FindMoveSpot(e, moved)) is not { } spot) return;

        Action<DropCandidate> put;
        if (e.Data.GetData(typeof(InsertableType)) is InsertableType type)
        {
            if (spot.Component is { } swapped)
            {
                _ = viewModel.SwapComponentAsync(model, swapped.Id, type);
                return;
            }

            put = candidate => _ = viewModel.InsertAsync(model, type, candidate);
        }
        else if (moved is not null)
        {
            put = candidate => _ = viewModel.MoveComponentAsync(model, moved.NodeId, candidate);
        }
        else
        {
            return;
        }

        IReadOnlyList<DropCandidate> candidates;
        if (spot.Pipe is not null)
            candidates = _viewModel.ResolveDropOnNode(spot.Pipe.Id) is { } onPipe ? [onPipe] : [];
        else
            candidates = _viewModel.ResolveDropOnEdge(spot.Edge!.Edge.Source, spot.Edge.Edge.Target, spot.Edge.Fraction);

        if (candidates.Count == 0)
            _viewModel.StatusMessage = "There is no modeled pipe or duct behind that line.";
        else if (candidates.Count == 1)
            put(candidates[0]);
        else
            AskWhichRun(model, put, candidates);
    }

    /// <summary>One line can stand for parallel runs. Pointing at a choice selects that run in Revit.</summary>
    private void AskWhichRun(Autodesk.Revit.DB.Document? model, Action<DropCandidate> put, IReadOnlyList<DropCandidate> candidates)
    {
        var menu = new ContextMenu { PlacementTarget = GraphPanel, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = "This line stands for parallel runs. Put it in:", IsEnabled = false });

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var parts = candidate.Run.NodeIds.Count - 2;
            var item = new MenuItem { Header = $"Run {i + 1} ({parts} {(parts == 1 ? "element" : "elements")})" };
            item.MouseEnter += (_, _) => _ = _viewModel!.PreviewRunAsync(model, candidate.Run);
            item.Click += (_, _) => put(candidate);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private DropSpot? FindDropSpot(DragEventArgs e)
    {
        if (_viewer?.Graph is not { } graph || GraphCanvas() is not { } canvas) return null;

        // The canvas carries the pan and zoom, so its own coordinates are the graph's.
        var at = e.GetPosition(canvas);
        var point = new Microsoft.Msagl.Core.Geometry.Point(at.X, at.Y);
        var toScreen = canvas.TransformToVisual(InspectCanvas);

        if (EditableAt(at) is { } component)
            return new DropSpot(null, null, component, CenterOf(component));

        var pipe = graph.Nodes.FirstOrDefault(n =>
            n.GeometryNode?.BoundingBox.Contains(point) == true && _viewModel?.ResolveDropOnNode(n.Id) is not null);
        if (pipe is not null)
            return new DropSpot(null, pipe, null, CenterOf(pipe));

        var scale = Math.Abs(_viewer.Transform[0, 0]);
        if (scale <= 0 || EdgeHitTester.Nearest(graph, point, DropReach / scale) is not { } hit) return null;
        return new DropSpot(hit, null, null, toScreen.Transform(new System.Windows.Point(hit.Point.X, hit.Point.Y)));

        System.Windows.Point CenterOf(Node node)
        {
            var center = node.GeometryNode.Center;
            return toScreen.Transform(new System.Windows.Point(center.X, center.Y));
        }
    }
}
