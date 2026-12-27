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
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Riser;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using SbPlus.Revit.UI.Controls;

namespace SbPlus.Revit.UI;

public partial class SystemBrowserPane : IDockablePaneProvider
{
    private const double HighlightEdgeWidth = 3;

    private GraphViewer? _viewer;
    private SystemBrowserViewModel? _viewModel;
    private bool _initialLoadDone;
    private readonly Dictionary<string, SymbolVisual> _symbolVisuals = [];
    private RiserOverlay? _riserOverlay;
    private SelectionOverlay? _selectionOverlay;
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

        viewModel.CaptureGraphFunc = scale => CaptureGraphAsPng(scale);
        viewModel.ThemeChanged += ApplyTheme;
        ApplyTheme(false);

        _viewer = new GraphViewer();
        _viewer.BindToPanel(GraphPanel);
        DebugLog.Write("Pane", "GraphViewer created and bound to panel");

        GraphPanel.LayoutUpdated += OnGraphPanelLayoutUpdated;

        viewModel.MsaglGraphUpdated += OnMsaglGraphUpdated;
        viewModel.NodeLabelsChanged += OnNodeLabelsChanged;
        viewModel.SymbolTextsChanged += ids =>
        {
            foreach (var id in ids)
            {
                if (_symbolVisuals.TryGetValue(id, out var visual)) visual.Redraw();
            }
        };

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemBrowserViewModel.HighlightedNodeIds))
                UpdateNodeHighlighting(viewModel.HighlightedNodeIds);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.HighlightedEdgeKeys))
                UpdateEdgeHighlighting(viewModel.HighlightedEdgeKeys);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.SelectionColor))
            {
                UpdateNodeHighlighting(viewModel.HighlightedNodeIds);
                UpdateEdgeHighlighting(viewModel.HighlightedEdgeKeys);
            }
            else if (e.PropertyName == nameof(SystemBrowserViewModel.IsInspectMode))
                OnInspectModeChanged(viewModel.IsInspectMode);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.CurrentInspectData))
                OnInspectDataChanged(viewModel.CurrentInspectData);
        };

        GraphPanel.PreviewMouseLeftButtonUp += OnGraphClick;
        // Preview runs before the viewer finishes a drag, so look at the result afterwards.
        GraphPanel.PreviewMouseLeftButtonUp += (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                ResnapMovedNodes();
                _selectionOverlay?.InvalidateVisual();
            }, System.Windows.Threading.DispatcherPriority.Background);
        GraphPanel.MouseMove += OnGraphMouseMove;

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

    private void OnMsaglGraphUpdated(Graph? graph)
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

            GraphPanel.Children.Clear();
            _riserOverlay = null;
            _selectionOverlay = null;
            _viewer = new GraphViewer();
            _viewer.BindToPanel(GraphPanel);

            if (graph is not null)
            {
                DebugLog.Write("Pane", "Setting _viewer.Graph...");
                PrepareSymbols(_viewer, graph);
                _viewer.Graph = graph;
                if (GraphCanvas() is { } canvas)
                {
                    if (RiserDiagram.Of(graph) is { } riser)
                        _riserOverlay = RiserOverlay.AddTo(canvas, riser);
                    else if (ConstructivePlan.Of(graph) is { } plan)
                        _riserOverlay = RiserOverlay.AddTo(canvas, plan);
                    _selectionOverlay = SelectionOverlay.AddTo(canvas, _viewer, graph);
                }
                if (keepTransform is not null)
                    _viewer.Transform = keepTransform;

                // Indexer, not ToDictionary: parallel edges share an endpoint pair, and the
                // highlight restore only needs one representative style per pair.
                _defaultEdgeStyles = new Dictionary<(string, string), (Microsoft.Msagl.Drawing.Color, double)>();
                foreach (var e in graph.Edges)
                    _defaultEdgeStyles[(e.Source, e.Target)] = (e.Attr.Color, e.Attr.LineWidth);
                DebugLog.Write("Pane", $"_viewer.Graph set OK — panel children now: {GraphPanel.Children.Count}");
            }
            else
            {
                DebugLog.Write("Pane", "Graph is null — panel cleared");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("Pane", $"RENDER ERROR: {ex}");
            if (_viewModel is not null)
                _viewModel.StatusMessage = $"Render error: {ex.Message}";
        }
    }

    /// <summary>
    /// Lays out a graph that uses component symbols and tells the viewer how to draw them.
    /// Graphs without symbols keep the viewer's own layout.
    /// </summary>
    private void PrepareSymbols(GraphViewer viewer, Graph graph)
    {
        _symbolVisuals.Clear();
        _nodeCenters = null;
        if (!graph.Nodes.Any(n => SymbolPlacement.Of(n) is not null)) return;

        SchematicLayoutEngine.Layout(graph, SymbolVisual.Measure);
        viewer.NeedToCalculateLayout = false;
        _nodeCenters = graph.Nodes.ToDictionary(n => n.Id, n => n.GeometryNode.Center);

        foreach (var node in graph.Nodes)
        {
            if (SymbolPlacement.Of(node) is not { Glyph: not null } placement) continue;
            viewer.RegisterLabelCreator(node, _ =>
            {
                var visual = new SymbolVisual(node, placement);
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

        // The border follows a component while it is dragged.
        if (e.LeftButton == MouseButtonState.Pressed && _selectionOverlay is { HasSelection: true })
            _selectionOverlay.InvalidateVisual();

        var obj = _viewer.ObjectUnderMouseCursor;

        if (_viewModel.IsInspectMode)
        {
            if (obj?.DrawingObject is Node inspectNode)
                _ = _viewModel.RequestInspectDataAsync(inspectNode.Id);
            else if (LinesAt(e) is { Count: > 0 } lines)
                _ = _viewModel.RequestEdgeInspectDataAsync(lines);
            else
                _ = _viewModel.RequestInspectDataAsync(null);

            var pos = e.GetPosition(InspectCanvas);
            System.Windows.Controls.Canvas.SetLeft(InspectOverlay, pos.X + 16);
            System.Windows.Controls.Canvas.SetTop(InspectOverlay, pos.Y + 16);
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

    private void OnGraphPanelLayoutUpdated(object? sender, EventArgs e)
    {
        for (int i = 0; i < GraphPanel.Children.Count; i++)
        {
            var child = GraphPanel.Children[i];
            if (child is not System.Windows.Controls.Canvas)
                System.Windows.Controls.Panel.SetZIndex(child, 100);
        }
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
    private void Redraw(Graph graph)
    {
        // Highlight colours sit on the graph itself; left on, they would be taken for its own.
        UpdateNodeHighlighting(null);
        UpdateEdgeHighlighting(null);

        var transform = _viewer!.Transform;
        OnMsaglGraphUpdated(graph);
        _viewer!.Transform = transform;

        UpdateNodeHighlighting(_viewModel?.HighlightedNodeIds);
        UpdateEdgeHighlighting(_viewModel?.HighlightedEdgeKeys);
    }

    private Canvas? GraphCanvas() => GraphPanel.Children.OfType<Canvas>().FirstOrDefault();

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
                FontSize = 11,
            });
        }

        InspectOverlay.Visibility = System.Windows.Visibility.Visible;
    }

    private void UpdateNodeHighlighting(HashSet<string>? highlightedIds)
    {
        _selectionOverlay?.Show(highlightedIds, SelectionColor);
    }

    private Microsoft.Msagl.Drawing.Color SelectionColor =>
        _viewModel?.SelectionColor ?? SystemBrowserViewModel.DefaultSelectionColor;

    private void UpdateEdgeHighlighting(HashSet<(string Source, string Target)>? keys)
    {
        if (_viewer?.Graph is null) return;

        foreach (var edge in _viewer.Graph.Edges)
        {
            // Keys come from the SysEdge; the MSAGL adapter may re-orient it, so match undirected.
            var highlighted = keys is not null
                && (keys.Contains((edge.Source, edge.Target)) || keys.Contains((edge.Target, edge.Source)));

            if (highlighted)
            {
                edge.Attr.Color = SelectionColor;
                edge.Attr.LineWidth = HighlightEdgeWidth;
            }
            else if (_defaultEdgeStyles is not null
                     && _defaultEdgeStyles.TryGetValue((edge.Source, edge.Target), out var style))
            {
                edge.Attr.Color = style.Color;
                edge.Attr.LineWidth = style.LineWidth;
            }
            else
            {
                edge.Attr.Color = Microsoft.Msagl.Drawing.Color.Black;
                edge.Attr.LineWidth = 1;
            }
        }

        InvalidateViewerObjects(o => o is Microsoft.Msagl.Drawing.Edge);
        _riserOverlay?.InvalidateVisual();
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

        // The selection border is for the screen, not for saved pictures and sheets.
        graphCanvas.Children.Remove(_selectionOverlay);
        try
        {
            return CaptureCanvasAsPng(graphCanvas, scale);
        }
        finally
        {
            if (_selectionOverlay is not null) graphCanvas.Children.Add(_selectionOverlay);
        }
    }

    private static byte[]? CaptureCanvasAsPng(Canvas graphCanvas, int scale)
    {
        var savedTransform = graphCanvas.RenderTransform;
        graphCanvas.RenderTransform = System.Windows.Media.Transform.Identity;
        graphCanvas.UpdateLayout();

        var contentBounds = VisualTreeHelper.GetDescendantBounds(graphCanvas);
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
        var uri = isDark
            ? new Uri("pack://application:,,,/SbPlus.Revit;component/UI/Themes/DarkTheme.xaml")
            : new Uri("pack://application:,,,/SbPlus.Revit;component/UI/Themes/LightTheme.xaml");
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
        DebugLog.Write("Pane", $"Theme applied: {(isDark ? "Dark" : "Light")}");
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
