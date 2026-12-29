using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.WpfGraphControl;
using SbPlus.Core.Editing;
using SbPlus.Core.Inspection;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Riser;
using SbPlus.Core.Selection;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using SbPlus.Revit.UI.Controls;

namespace SbPlus.Revit.UI;

public partial class SystemBrowserPane : IDockablePaneProvider
{
    /// <summary>Null while no graph is shown: MSAGL's viewer fails on the mouse wheel without one.</summary>
    private GraphViewer? _viewer;
    private SystemBrowserViewModel? _viewModel;
    private bool _initialLoadDone;
    private bool _isAtStart;
    private readonly Dictionary<string, SymbolVisual> _symbolVisuals = [];
    private RiserOverlay? _riserOverlay;
    private FlowArrowOverlay? _flowArrows;
    private SelectionOverlay? _selectionOverlay;
    private ResourceDictionary? _theme;
    private DrawingPalette _palette = DrawingPalette.Light;
    private GraphColors? _colors;
    private Dictionary<string, Microsoft.Msagl.Core.Geometry.Point>? _nodeCenters;
    private Dictionary<(string Source, string Target), (Microsoft.Msagl.Drawing.Color Color, double LineWidth)>? _defaultEdgeStyles;

    public SystemBrowserPane()
    {
        InitializeComponent();
    }

    public void Initialize(SystemBrowserViewModel viewModel)
    {
        DebugLog.Write("Pane", "Initialize begin");
        _viewModel = viewModel;
        DataContext = viewModel;
        Dispatcher.UnhandledException += OnUnhandledException;

        viewModel.CaptureGraphFunc = scale => CaptureGraphAsPng(scale);
        viewModel.DrawOnPaper = DrawOnPaper;
        viewModel.ThemeChanged += ApplyTheme;
        ApplyTheme(false);

        viewModel.MsaglGraphUpdated += OnMsaglGraphUpdated;
        viewModel.NodeLabelsChanged += OnNodeLabelsChanged;
        viewModel.SymbolTextsChanged += ids =>
        {
            foreach (var id in ids)
            {
                if (_symbolVisuals.TryGetValue(id, out var visual)) visual.Redraw();
            }
        };

        viewModel.RevitSelectionChanged += Reveal;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemBrowserViewModel.MarkedSelection) or nameof(SystemBrowserViewModel.SelectionColor))
                ShowSelection(viewModel.MarkedSelection);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.IsInspectMode))
                OnInspectModeChanged(viewModel.IsInspectMode);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.CurrentInspectData))
                OnInspectDataChanged(viewModel.CurrentInspectData);
        };

        GraphPanel.PreviewMouseWheel += (_, _) => _isAtStart = false;
        GraphPanel.PreviewMouseDown += (_, _) => _isAtStart = false;
        // The viewer scales the drawing with the pane, so a readable start is set again after it has done so.
        GraphPanel.SizeChanged += (_, _) => Dispatcher.BeginInvoke(
            () => { if (_isAtStart) OpenAtStart(); }, System.Windows.Threading.DispatcherPriority.Loaded);

        GraphPanel.PreviewMouseLeftButtonUp += OnGraphClick;
        // Preview runs before the viewer finishes a drag, so look at the result afterwards.
        GraphPanel.PreviewMouseLeftButtonUp += (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                ResnapMovedNodes();
                _flowArrows?.InvalidateVisual();
                _selectionOverlay?.InvalidateVisual();
            }, System.Windows.Threading.DispatcherPriority.Background);
        GraphPanel.MouseMove += OnGraphMouseMove;
        ListenForEdits();
        ListenForSymbolMenu(); // last, because other handlers of a right-click come first

        viewModel.StartSelectionPolling();
        viewModel.StartParameterPolling();

        Loaded += (_, _) =>
        {
            DebugLog.Write("Pane", $"Loaded event fired, _initialLoadDone={_initialLoadDone}");
            if (!_initialLoadDone)
            {
                _initialLoadDone = true;
                DebugLog.Write("Pane", "Triggering initial LoadSystemsCommand");
                viewModel.LoadSystemsCommand.Execute(null);
            }
        };

        IsVisibleChanged += (_, e) =>
        {
            DebugLog.Write("Pane", $"IsVisibleChanged: NewValue={e.NewValue}, _initialLoadDone={_initialLoadDone}");
            viewModel.OnPaneVisibleChanged(e.NewValue is true);
            if (e.NewValue is true && _initialLoadDone)
            {
                DebugLog.Write("Pane", "Triggering LoadSystemsCommand from visibility change");
                viewModel.LoadSystemsCommand.Execute(null);
            }
        };

        DebugLog.Write("Pane", "Initialize complete");
    }

    private void OnMsaglGraphUpdated(Graph? graph) => ShowGraph(graph, keepLayout: false);

    /// <param name="keepLayout">Leaves everything where it is, for a graph that is already laid out.</param>
    private void ShowGraph(Graph? graph, bool keepLayout)
    {
        DebugLog.Write("Pane", $"OnMsaglGraphUpdated: graph={(graph is null ? "null" : $"{graph.NodeCount} nodes, {graph.EdgeCount} edges")}, thread={Environment.CurrentManagedThreadId}");
        try
        {
            var panelSize = $"{GraphPanel.ActualWidth:F0}x{GraphPanel.ActualHeight:F0}";
            var childCount = GraphPanel.Children.Count;
            DebugLog.Write("Pane", $"Panel state before: size={panelSize}, children={childCount}");

            var keepTransform = _viewModel?.KeepViewOnUpdate == true && _viewer?.Graph is not null
                ? _viewer.Transform
                : null;

            RemoveViewer();

            if (graph is not null)
            {
                var viewer = _viewer = AddViewer();
                DebugLog.Write("Pane", "Setting _viewer.Graph...");
                if (_colors?.Graph != graph) _colors = new GraphColors(graph);
                _colors.Apply(_palette);
                PrepareSymbols(viewer, graph, keepLayout);
                viewer.Graph = graph;
                // The viewer reports a failed layout in a message box, and another drawing can come while it is open.
                if (_viewer != viewer) return;
                if (GraphCanvas() is { } canvas)
                {
                    if (RiserDiagram.Of(graph) is { } riser)
                        _riserOverlay = RiserOverlay.AddTo(canvas, riser, _palette);
                    else if (ConstructivePlan.Of(graph) is { } plan)
                        _riserOverlay = RiserOverlay.AddTo(canvas, plan, _palette);
                    _flowArrows = FlowArrowOverlay.AddTo(canvas, graph);
                    _selectionOverlay = SelectionOverlay.AddTo(canvas, _viewer, graph);
                }
                if (keepTransform is not null)
                    _viewer.Transform = keepTransform;
                else
                    OpenAtStart();

                // Indexer, not ToDictionary: parallel edges share an endpoint pair, and the
                // highlight restore only needs one representative style per pair.
                _defaultEdgeStyles = new Dictionary<(string, string), (Microsoft.Msagl.Drawing.Color, double)>();
                foreach (var e in graph.Edges)
                    _defaultEdgeStyles[(e.Source, e.Target)] = (e.Attr.Color, e.Attr.LineWidth);
                DebugLog.Write("Pane", $"_viewer.Graph set OK — panel children now: {GraphPanel.Children.Count}");
            }
            else
            {
                _colors = null;
                DebugLog.Write("Pane", "Graph is null — panel cleared");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("Pane", $"RENDER ERROR: {ex}");
            RemoveViewer(); // half a drawing would fail again on the next click
            if (_viewModel is not null)
                _viewModel.StatusMessage = $"Render error: {ex.Message}";
        }
    }

    /// <summary>
    /// Every viewer gets a container of its own and keeps it when it is replaced. It reads the size of its
    /// parent at each zoom or pan, and mouse input that was already on its way can still reach it then.
    /// </summary>
    private GraphViewer AddViewer()
    {
        var container = new DockPanel();
        GraphPanel.Children.Add(container);
        var viewer = new GraphViewer();
        viewer.BindToPanel(container);
        return viewer;
    }

    private void RemoveViewer()
    {
        // The viewer holds the mouse while it is panned.
        var holder = _viewer?.GraphCanvas.IsMouseCaptureWithin == true ? Mouse.Captured : null;
        GraphPanel.Children.Clear();
        _viewer = null;
        _riserOverlay = null;
        _flowArrows = null;
        _selectionOverlay = null;
        if (holder is null) return;

        // Only now: letting go makes WPF send a mouse move, and a canvas still in the pane would take the mouse again.
        Mouse.Capture(null);
        if (Mouse.Captured != holder) return;
        // WPF keeps the holder when another window took the mouse from it. Taking the mouse back replaces it.
        Mouse.Capture(GraphPanel);
        Mouse.Capture(null);
    }

    /// <summary>
    /// Lays out a graph that uses component symbols and tells the viewer how to draw them.
    /// Graphs without symbols keep the viewer's own layout.
    /// </summary>
    private void PrepareSymbols(GraphViewer viewer, Graph graph, bool keepLayout)
    {
        _symbolVisuals.Clear();
        _nodeCenters = null;
        if (keepLayout) viewer.NeedToCalculateLayout = false;
        if (!graph.Nodes.Any(n => SymbolPlacement.Of(n) is not null)) return;

        if (!keepLayout) SchematicLayoutEngine.Layout(graph, SymbolVisual.Measure);
        viewer.NeedToCalculateLayout = false;
        _nodeCenters = graph.Nodes.ToDictionary(n => n.Id, n => n.GeometryNode.Center);

        foreach (var node in graph.Nodes)
        {
            if (SymbolPlacement.Of(node) is not { Glyph: not null } placement) continue;
            viewer.RegisterLabelCreator(node, _ =>
            {
                var visual = new SymbolVisual(node, placement, _palette);
                _symbolVisuals[node.Id] = visual;
                return visual;
            });
        }
    }

    /// <summary>After the user dragged a component, snaps its lines back onto connection points.</summary>
    private void ResnapMovedNodes()
    {
        if (_viewer?.Graph is not { } graph || _nodeCenters is null) return;
        if (graph.Nodes.All(n => _nodeCenters.TryGetValue(n.Id, out var was) && was == n.GeometryNode.Center)) return;

        try
        {
            if (RiserDiagram.Of(graph) is not null)
            {
                // Position carries meaning on a riser drawing, so the component goes back.
                Redraw(graph);
                return;
            }

            SchematicLayoutEngine.Reroute(graph);
            _nodeCenters = graph.Nodes.ToDictionary(n => n.Id, n => n.GeometryNode.Center);
            foreach (var visual in _symbolVisuals.Values)
                visual.Redraw();
            InvalidateViewerObjects(_ => true);
            _riserOverlay?.InvalidateVisual();
        }
        catch (Exception ex)
        {
            DebugLog.Write("Pane", $"Re-snap after drag failed: {ex}");
        }
    }

    private void OnGraphClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is null || _viewer is null) return;
        if (_viewModel.IsInspectMode) return;
        // Clicks in a menu that was opened on the drawing come here too.
        if (e.OriginalSource is Visual source && PresentationSource.FromVisual(source) != PresentationSource.FromVisual(GraphPanel)) return;

        var obj = _viewer.ObjectUnderMouseCursor;
        if (obj?.DrawingObject is Node node)
        {
            _ = _viewModel.OnGraphSelectionChanged([node.Id]);
        }
        else if (obj?.DrawingObject is Microsoft.Msagl.Drawing.Edge edge)
        {
            _ = _viewModel.OnGraphEdgeClicked(edge.Source, edge.Target);
        }
    }

    private void OnGraphMouseMove(object sender, MouseEventArgs e)
    {
        if (_viewModel is null || _viewer is null) return;

        // Arrows and the border follow a component while it is dragged.
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _flowArrows?.InvalidateVisual();
            if (_selectionOverlay is { HasSelection: true }) _selectionOverlay.InvalidateVisual();
        }

        var obj = _viewer.ObjectUnderMouseCursor;

        if (_viewModel.IsInspectMode)
        {
            if (obj?.DrawingObject is Node inspectNode)
                _ = _viewModel.RequestInspectDataAsync(inspectNode.Id);
            else if (LinesAt(e) is { Count: > 0 } lines)
                _ = _viewModel.RequestEdgeInspectDataAsync(lines);
            else
                _ = _viewModel.RequestInspectDataAsync(null);

            PlaceInspectOverlay(e.GetPosition(InspectCanvas));
            return;
        }

        if (obj?.DrawingObject is Node node)
        {
            GraphPanel.ToolTip = _viewModel.GetNodeTooltip(node.Id);
        }
        else if (obj?.DrawingObject is Microsoft.Msagl.Drawing.Edge edge)
        {
            GraphPanel.ToolTip = _viewModel.GetEdgeTooltip(edge.Source, edge.Target);
        }
        else
        {
            GraphPanel.ToolTip = null;
        }
    }

    /// <summary>The lines under the pointer, by distance and not by the viewer's exact hit test: they are
    /// thin, and those that leave one connection point lie on top of each other.</summary>
    private IReadOnlyList<EdgeHit> LinesAt(MouseEventArgs e)
    {
        const double Reach = 8;
        if (_viewer?.Graph is not { } graph || GraphCanvas() is not { } canvas) return [];

        var scale = Math.Abs(_viewer.Transform[0, 0]);
        if (scale <= 0) return [];
        var at = e.GetPosition(canvas);
        return EdgeHitTester.AllNearest(graph, new Microsoft.Msagl.Core.Geometry.Point(at.X, at.Y), Reach / scale);
    }

    private void OnNodeLabelsChanged(Dictionary<string, string> updates)
    {
        if (_viewer?.Graph is null) return;

        var graph = _viewer.Graph;
        var anyChanged = false;
        foreach (var (nodeId, newLabel) in updates)
        {
            var drawNode = graph.FindNode(nodeId);
            if (drawNode is null || drawNode.LabelText == newLabel) continue;
            drawNode.LabelText = newLabel;
            anyChanged = true;
        }
        if (!anyChanged) return;

        // GraphViewer.Invalidate() is a documented no-op in MSAGL's WpfGraphControl, and the
        // per-node overload repositions but never repaints label text (the TextBlock field is
        // internal to MSAGL). Rebuilding via the same path OnMsaglGraphUpdated already uses is
        // the only way to make updated LabelText visible; save/restore Transform to keep pan/zoom.
        Redraw(graph);
    }

    /// <summary>Draws the graph again from its layout, keeping pan, zoom and highlighting.</summary>
    private void Redraw(Graph graph, bool keepLayout = false)
    {
        // Highlight colours sit on the graph itself; left on, they would be taken for its own.
        ShowSelection(null);

        var (transform, atStart) = (_viewer!.Transform, _isAtStart);
        ShowGraph(graph, keepLayout);
        if (_viewer is null) return; // it could not be drawn
        _viewer.Transform = transform;
        _isAtStart = atStart;

        ShowSelection(_viewModel?.MarkedSelection);
    }

    /// <summary>Shows a new drawing at a size that can be read, and until the user moves it again after a resize.</summary>
    private void OpenAtStart()
    {
        _isAtStart = true;
        if (_viewer?.Graph is { } graph)
            Show(StartView.Of(graph, _viewModel?.DisplayedGraph, GraphPanel.ActualWidth, GraphPanel.ActualHeight));
    }

    private void OnFitClick(object sender, RoutedEventArgs e)
    {
        _isAtStart = false;
        if (_viewer?.Graph is { } graph)
            Show(StartView.Whole(graph, GraphPanel.ActualWidth, GraphPanel.ActualHeight));
    }

    /// <summary>Brings the selection into the pane when none of it is there; the drawing may be larger than the pane.</summary>
    private void Reveal(SelectionMarks? marks)
    {
        if (marks is null || _viewer?.Graph is not { } graph || GraphPanel.ActualWidth <= 0 || GraphPanel.ActualHeight <= 0) return;

        var boxes = graph.Nodes
            .Where(n => marks.Components.Contains(n.Id) || marks.RunPoints.Contains(n.Id))
            .Select(n => n.GeometryNode.BoundingBox)
            .Concat(graph.Edges
                .Where(e => marks.HasLine(e.Source, e.Target) && e.GeometryEdge?.Curve is not null)
                .Select(e => e.GeometryEdge.Curve.BoundingBox))
            .ToList();
        var shown = _viewer.ClientViewportMappedToGraph;
        if (boxes.Count == 0 || boxes.Any(shown.Intersects)) return;

        _isAtStart = false;
        Show(StartView.Around(graph, boxes[0].Center, Math.Abs(_viewer.Transform[0, 0]), GraphPanel.ActualWidth, GraphPanel.ActualHeight));
    }

    private void Show(StartView? view)
    {
        if (view is not { } v || _viewer is null) return;
        // The drawing's Y axis points up, the pane's down.
        _viewer.Transform = new Microsoft.Msagl.Core.Geometry.Curves.PlaneTransformation(
            v.Scale, 0, GraphPanel.ActualWidth / 2 - v.Scale * v.Center.X,
            0, -v.Scale, GraphPanel.ActualHeight / 2 + v.Scale * v.Center.Y);
    }

    private Canvas? GraphCanvas() => _viewer?.GraphCanvas;

    private void OnInspectModeChanged(bool isInspect)
    {
        GraphPanel.Cursor = isInspect ? Cursors.Help : Cursors.Arrow;
        if (!isInspect)
        {
            InspectOverlay.Visibility = System.Windows.Visibility.Collapsed;
            InspectPanel.Children.Clear();
        }
    }

    private void OnInspectDataChanged(InspectData? data)
    {
        InspectPanel.Children.Clear();

        if (data is null)
        {
            InspectOverlay.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        InspectPanel.Children.Add(new TextBlock
        {
            Text = data.Title,
            FontWeight = System.Windows.FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 0, 0, 4),
        });

        foreach (var prop in data.Properties)
        {
            var text = prop.Unit is not null
                ? $"{prop.Label}: {prop.Value} {prop.Unit}"
                : $"{prop.Label}: {prop.Value}";

            InspectPanel.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        InspectOverlay.Visibility = System.Windows.Visibility.Visible;
        PlaceInspectOverlay(Mouse.GetPosition(InspectCanvas));
    }

    /// <summary>Puts the bubble beside the pointer, on the side where the pane has room for all of it.</summary>
    private void PlaceInspectOverlay(System.Windows.Point pointer)
    {
        const double Gap = 16;
        InspectOverlay.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = InspectOverlay.DesiredSize;
        Canvas.SetLeft(InspectOverlay, Beside(pointer.X, size.Width, InspectCanvas.ActualWidth));
        Canvas.SetTop(InspectOverlay, Beside(pointer.Y, size.Height, InspectCanvas.ActualHeight));

        static double Beside(double at, double length, double room)
        {
            var place = at + Gap + length <= room ? at + Gap
                : at - Gap - length >= 0 ? at - Gap - length
                : room - length;
            return Math.Max(0, place);
        }
    }

    private Microsoft.Msagl.Drawing.Color SelectionColor =>
        _palette.Readable(_viewModel?.SelectionColor ?? SystemBrowserViewModel.DefaultSelectionColor);

    /// <summary>The one selection effect of all disciplines: a border around components, colour on lines.</summary>
    private void ShowSelection(SelectionMarks? marks)
    {
        _selectionOverlay?.Show(marks, SelectionColor);
        if (_viewer?.Graph is null) return;

        foreach (var edge in _viewer.Graph.Edges)
        {
            var hasOwn = false;
            (Microsoft.Msagl.Drawing.Color Color, double LineWidth) style = default;
            if (_defaultEdgeStyles is not null)
                hasOwn = _defaultEdgeStyles.TryGetValue((edge.Source, edge.Target), out style);

            if (marks?.HasLine(edge.Source, edge.Target) == true)
            {
                edge.Attr.Color = SelectionColor;
                edge.Attr.LineWidth = Math.Max(SelectionOverlay.LineWidth, style.LineWidth);
            }
            else if (hasOwn)
            {
                edge.Attr.Color = style.Color;
                edge.Attr.LineWidth = style.LineWidth;
            }
            else
            {
                edge.Attr.Color = _palette.MapLine(Microsoft.Msagl.Drawing.Color.Black);
                edge.Attr.LineWidth = MsaglGraphAdapter.LineWidth;
            }
        }

        InvalidateViewerObjects(o => o is Microsoft.Msagl.Drawing.Edge);
        _riserOverlay?.InvalidateVisual();
        _flowArrows?.InvalidateVisual();
    }

    /// <summary>Repaints every already-rendered viewer object whose drawing object matches.
    /// GraphViewer.Invalidate() without arguments is a documented no-op; only this overload repaints.</summary>
    private void InvalidateViewerObjects(Func<DrawingObject, bool> predicate)
    {
        if (_viewer is null) return;

        foreach (var entity in _viewer.Entities.ToList())
        {
            if (entity.DrawingObject is not null && predicate(entity.DrawingObject))
                _viewer.Invalidate(entity);
        }
    }

    public byte[]? CaptureGraphAsPng(int scale = 4)
    {
        if (_viewer?.Graph is null) return null;

        if (GraphCanvas() is not { } graphCanvas) return null;

        var savedTransform = graphCanvas.RenderTransform;
        graphCanvas.RenderTransform = System.Windows.Media.Transform.Identity;
        graphCanvas.UpdateLayout();

        // Not the bounds of the canvas: the viewer keeps an invisible rectangle on it, as large as the pane
        // at some earlier zoom, which would add an empty margin that changes from one capture to the next.
        var contentBounds = Rect.Empty;
        foreach (UIElement child in graphCanvas.Children)
        {
            if (child is System.Windows.Shapes.Rectangle { Fill: null or SolidColorBrush { Color.A: 0 } }) continue;
            var bounds = VisualTreeHelper.GetDescendantBounds(child);
            if (!bounds.IsEmpty) contentBounds.Union(child.TransformToAncestor(graphCanvas).TransformBounds(bounds));
        }

        if (contentBounds.IsEmpty || contentBounds.Width < 1 || contentBounds.Height < 1)
        {
            graphCanvas.RenderTransform = savedTransform;
            return null;
        }

        var width = (int)Math.Ceiling(contentBounds.Width * scale);
        var height = (int)Math.Ceiling(contentBounds.Height * scale);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var brush = new VisualBrush(graphCanvas)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = contentBounds,
                Stretch = Stretch.Uniform,
                RelativeTransform = new ScaleTransform(1, -1, 0.5, 0.5),
            };
            // The drawing's own background ends where it was laid out; a moved component can be outside it.
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        graphCanvas.RenderTransform = savedTransform;

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public void ApplyTheme(bool isDark)
    {
        // Only the colors change. The control styles stay, and look them up by key.
        if (_theme is not null) Resources.MergedDictionaries.Remove(_theme);
        _theme = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/SbPlus.Revit;component/UI/Themes/{(isDark ? "Dark" : "Light")}Theme.xaml"),
        };
        Resources.MergedDictionaries.Add(_theme);
        SetPalette(isDark ? DrawingPalette.Dark : DrawingPalette.Light);
        DebugLog.Write("Pane", $"Theme applied: {(isDark ? "Dark" : "Light")}");
    }

    private void SetPalette(DrawingPalette palette)
    {
        var background = palette.Background;
        GraphPanel.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(background.R, background.G, background.B));
        if (_palette == palette) return;

        _palette = palette;
        if (_viewer?.Graph is { } graph) Redraw(graph, keepLayout: true);
    }

    /// <summary>Runs a capture with the drawing in its paper colors, whatever the pane shows.</summary>
    private void DrawOnPaper(Action capture)
    {
        var shown = _palette;
        SetPalette(DrawingPalette.Light);
        try
        {
            capture();
        }
        finally
        {
            SetPalette(shown);
        }
    }

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState
        {
            DockPosition = DockPosition.Right,
            MinimumWidth = 300,
            MinimumHeight = 300,
        };
        data.VisibleByDefault = false;
    }
}
