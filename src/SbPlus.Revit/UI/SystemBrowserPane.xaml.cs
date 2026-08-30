using Autodesk.Revit.UI;
using Microsoft.Msagl.WpfGraphControl;

namespace SbPlus.Revit.UI;

public partial class SystemBrowserPane : IDockablePaneProvider
{
    private GraphViewer? _viewer;

    public SystemBrowserPane()
    {
        InitializeComponent();
    }

    public void Initialize(SystemBrowserViewModel viewModel)
    {
        DataContext = viewModel;

        _viewer = new GraphViewer();
        _viewer.BindToPanel(GraphPanel);

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemBrowserViewModel.MsaglGraph))
            {
                if (viewModel.MsaglGraph is not null)
                    _viewer.Graph = viewModel.MsaglGraph;
            }
        };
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
