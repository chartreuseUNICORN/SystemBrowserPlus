using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.UI;

/// <summary>Dragging a component from the palette onto a drawn run.</summary>
public partial class SystemBrowserPane
{
    /// <summary>How close to a line, in screen pixels, a drop has to be.</summary>
    private const double DropReach = 14;

    private System.Windows.Point? _dragStart;
    private InsertableType? _dragType;

    /// <summary>What lies under the pointer: a drawn line, or a pipe that is drawn as a node.</summary>
    private sealed record DropSpot(EdgeHit? Edge, Node? Pipe, System.Windows.Point Screen);

    private void OnComponentMouseDown(object sender, MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(ComponentList, (DependencyObject)e.OriginalSource) as ListBoxItem;
        _dragType = item?.DataContext as InsertableType;
        _dragStart = _dragType is null ? null : e.GetPosition(ComponentList);
    }

    private void OnComponentMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragType is not { } type || e.LeftButton != MouseButtonState.Pressed) return;

        var moved = e.GetPosition(ComponentList) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragStart = null;
        try
        {
            DragDrop.DoDragDrop(ComponentList, new DataObject(typeof(InsertableType), type), DragDropEffects.Copy);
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

    private void OnComponentDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var spot = e.Data.GetDataPresent(typeof(InsertableType)) ? FindDropSpot(e) : null;
        e.Effects = spot is null ? DragDropEffects.None : DragDropEffects.Copy;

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
        if (_viewModel is null || e.Data.GetData(typeof(InsertableType)) is not InsertableType type) return;
        if (FindDropSpot(e) is not { } spot) return;

        IReadOnlyList<DropCandidate> candidates;
        if (spot.Pipe is not null)
            candidates = _viewModel.ResolveDropOnNode(spot.Pipe.Id) is { } onPipe ? [onPipe] : [];
        else
            candidates = _viewModel.ResolveDropOnEdge(spot.Edge!.Edge.Source, spot.Edge.Edge.Target, spot.Edge.Fraction);

        if (candidates.Count == 0)
            _viewModel.StatusMessage = "There is no modeled pipe or duct behind that line.";
        else if (candidates.Count == 1)
            _ = _viewModel.InsertAsync(type, candidates[0]);
        else
            AskWhichRun(type, candidates);
    }

    /// <summary>One line can stand for parallel runs. Pointing at a choice selects that run in Revit.</summary>
    private void AskWhichRun(InsertableType type, IReadOnlyList<DropCandidate> candidates)
    {
        var menu = new ContextMenu { PlacementTarget = GraphPanel, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = "This line stands for parallel runs. Insert in:", IsEnabled = false });

        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var parts = candidate.Run.NodeIds.Count - 2;
            var item = new MenuItem { Header = $"Run {i + 1} ({parts} {(parts == 1 ? "element" : "elements")})" };
            item.MouseEnter += (_, _) => _ = _viewModel!.PreviewRunAsync(candidate.Run);
            item.Click += (_, _) => _ = _viewModel!.InsertAsync(type, candidate);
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

        var pipe = graph.Nodes.FirstOrDefault(n =>
            n.GeometryNode?.BoundingBox.Contains(point) == true && _viewModel?.ResolveDropOnNode(n.Id) is not null);
        if (pipe is not null)
        {
            var center = pipe.GeometryNode.Center;
            return new DropSpot(null, pipe, toScreen.Transform(new System.Windows.Point(center.X, center.Y)));
        }

        var scale = Math.Abs(_viewer.Transform[0, 0]);
        if (scale <= 0 || EdgeHitTester.Nearest(graph, point, DropReach / scale) is not { } hit) return null;
        return new DropSpot(hit, null, toScreen.Transform(new System.Windows.Point(hit.Point.X, hit.Point.Y)));
    }
}
