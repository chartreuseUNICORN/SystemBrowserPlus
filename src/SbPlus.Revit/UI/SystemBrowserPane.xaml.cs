using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.WpfGraphControl;
using SbPlus.Core.Inspection;
using SbPlus.Revit.App;

namespace SbPlus.Revit.UI;

public partial class SystemBrowserPane : IDockablePaneProvider
{
    private static readonly Microsoft.Msagl.Drawing.Color HighlightColor = new(255, 255, 200);
    private static readonly Microsoft.Msagl.Drawing.Color DefaultFill = Microsoft.Msagl.Drawing.Color.White;

    private GraphViewer? _viewer;
    private SystemBrowserViewModel? _viewModel;
    private bool _initialLoadDone;
    private Dictionary<string, Microsoft.Msagl.Drawing.Color>? _defaultFills;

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

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemBrowserViewModel.HighlightedNodeIds))
                UpdateNodeHighlighting(viewModel.HighlightedNodeIds);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.IsInspectMode))
                OnInspectModeChanged(viewModel.IsInspectMode);
            else if (e.PropertyName == nameof(SystemBrowserViewModel.CurrentInspectData))
                OnInspectDataChanged(viewModel.CurrentInspectData);
        };

        GraphPanel.PreviewMouseLeftButtonUp += OnGraphClick;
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

            GraphPanel.Children.Clear();
            _viewer = new GraphViewer();
            _viewer.BindToPanel(GraphPanel);

            if (graph is not null)
            {
                DebugLog.Write("Pane", "Setting _viewer.Graph...");
                _viewer.Graph = graph;
                _defaultFills = graph.Nodes.ToDictionary(
                    n => n.Id, n => n.Attr.FillColor);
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

        var obj = _viewer.ObjectUnderMouseCursor;

        if (_viewModel.IsInspectMode)
        {
            if (obj?.DrawingObject is Node inspectNode)
                _ = _viewModel.RequestInspectDataAsync(inspectNode.Id);
            else if (obj?.DrawingObject is Microsoft.Msagl.Drawing.Edge inspectEdge)
                _ = _viewModel.RequestEdgeInspectDataAsync(inspectEdge.Source, inspectEdge.Target);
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
        var transform = _viewer.Transform;
        OnMsaglGraphUpdated(graph);
        _viewer!.Transform = transform;
    }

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
        if (_viewer?.Graph is null) return;

        foreach (var node in _viewer.Graph.Nodes)
        {
            node.Attr.FillColor = highlightedIds?.Contains(node.Id) == true
                ? HighlightColor
                : _defaultFills?.GetValueOrDefault(node.Id, DefaultFill) ?? DefaultFill;
        }

        _viewer.Invalidate();
    }

    public byte[]? CaptureGraphAsPng(int scale = 4)
    {
        if (_viewer?.Graph is null) return null;

        Canvas? graphCanvas = null;
        for (int i = 0; i < GraphPanel.Children.Count; i++)
        {
            if (GraphPanel.Children[i] is Canvas c)
            {
                graphCanvas = c;
                break;
            }
        }
        if (graphCanvas is null) return null;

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
