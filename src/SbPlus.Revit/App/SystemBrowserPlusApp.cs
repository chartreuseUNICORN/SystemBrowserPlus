using System.Reflection;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SbPlus.Revit.Inspection;
using SbPlus.Revit.Settings;
using SbPlus.Revit.Sync;
using SbPlus.Revit.UI;

namespace SbPlus.Revit.App;

public class SystemBrowserPlusApp : IExternalApplication
{
    public static readonly DockablePaneId PaneId =
        new(new Guid("7358E844-AE81-48AA-87F8-99B0DF908AE1"));

    private static SystemBrowserViewModel? _viewModel;
    private static SettingsStore? _settingsStore;
    private static ThemeService? _themeService;
    private Autodesk.Revit.DB.Document? _activeDocument;

    /// <summary>What the pane shows. Null when the add-in did not start, or in a hot-reloaded copy of a command.</summary>
    internal static SystemBrowserViewModel? ViewModel => _viewModel;

    /// <summary>Settings and symbols of this session. Null when <see cref="ViewModel"/> is.</summary>
    internal static SettingsStore? Settings => _settingsStore;
    internal static ThemeService? Theme => _themeService;

    public Result OnStartup(UIControlledApplication application)
    {
        DebugLog.Write("App", "OnStartup begin");

        RegisterDockablePane(application);
        CreateRibbonPanel(application);
        AddShowSystemsEntries(application);

        application.ControlledApplication.DocumentOpened += OnDocumentOpened;
        application.ControlledApplication.DocumentClosing += OnDocumentClosing;
        application.ControlledApplication.DocumentChanged += OnDocumentChanged;
        application.ViewActivated += OnViewActivated;

        DebugLog.Write("App", $"OnStartup complete — log file: {DebugLog.FilePath}");
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        DebugLog.Write("App", "OnShutdown");
        _viewModel?.StopSelectionPolling();

        application.ControlledApplication.DocumentOpened -= OnDocumentOpened;
        application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
        application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
        application.ViewActivated -= OnViewActivated;

        return Result.Succeeded;
    }

    private void OnDocumentOpened(object? sender, DocumentOpenedEventArgs e)
    {
        DebugLog.Write("App", $"DocumentOpened: {e.Document?.Title ?? "(null)"}");
        // The symbol editor reads families in the background. One the user opens also activates its view.
        if (e.Document?.IsFamilyDocument == true) return;
        _viewModel?.OnDocumentAvailable();
    }

    private void OnDocumentClosing(object? sender, DocumentClosingEventArgs e)
    {
        DebugLog.Write("App", $"DocumentClosing: {e.Document?.Title ?? "(null)"}");
        // A document closed in the background, such as a family that was only read, is not the one shown.
        if (_activeDocument is { IsValidObject: true } active && !active.Equals(e.Document)) return;
        _activeDocument = null;
        _viewModel?.OnDocumentClosing();
    }

    private void OnViewActivated(object? sender, ViewActivatedEventArgs e)
    {
        // The view that was left may belong to a document that has been closed.
        var prev = e.PreviousActiveView is { IsValidObject: true } left ? left.Document?.Title : null;
        var curr = e.CurrentActiveView?.Document?.Title;
        DebugLog.Write("App", $"ViewActivated: prev={prev ?? "(null)"} curr={curr ?? "(null)"}");

        _activeDocument = e.CurrentActiveView?.Document;

        if (prev != curr)
        {
            DebugLog.Write("App", "Document changed — calling OnDocumentAvailable");
            _viewModel?.OnDocumentAvailable();
        }
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (_viewModel is null) return;

        // Element ids repeat across documents, so a change in a background document must not count.
        if (_activeDocument is { IsValidObject: true } active && !active.Equals(e.GetDocument())) return;

        try
        {
            _viewModel.OnModelChanged(ModelChangeWatcher.Read(e));
        }
        catch (Exception ex)
        {
            // A schematic refresh must never interfere with the user's own edit.
            DebugLog.Write("App", $"DocumentChanged ERROR: {ex}");
        }
    }

    private void RegisterDockablePane(UIControlledApplication application)
    {
        DebugLog.Write("App", "RegisterDockablePane begin");
        _settingsStore = new SettingsStore();
        _settingsStore.Load();
        _themeService = new ThemeService();
        _themeService.Initialize(application);
        _viewModel = new SystemBrowserViewModel(_settingsStore, _themeService);
        SystemBrowserViewModel.RegisterInspectProvider(new DuctInspectDataProvider());
        SystemBrowserViewModel.RegisterInspectProvider(new PipingInspectDataProvider());
        var paneProvider = new SystemBrowserPane();
        paneProvider.Initialize(_viewModel);
        _viewModel.ApplyInitialTheme();

        if (!DockablePane.PaneIsRegistered(PaneId))
        {
            application.RegisterDockablePane(PaneId, "SystemBrowser+", paneProvider);
            DebugLog.Write("App", "Pane registered");
        }
        else
        {
            DebugLog.Write("App", "Pane already registered");
        }
    }

    /// <summary>
    /// Offers <see cref="ShowSelectedSystemsCommand"/> for the selection: on the Modify tab, and in the
    /// right-click menu, which the API of Revit 2024 cannot extend.
    /// </summary>
    private static void AddShowSystemsEntries(UIControlledApplication application)
    {
        Try(ModifyTabPanel.Create);
#if REVIT2025_OR_GREATER
        Try(ShowSystemsContextMenu.Register);
#endif

        void Try(Action<UIControlledApplication> add)
        {
            try
            {
                add(application);
            }
            catch (Exception ex)
            {
                // The pane works without it.
                DebugLog.Write("App", $"AddShowSystemsEntries ERROR: {ex}");
            }
        }
    }

    private void CreateRibbonPanel(UIControlledApplication application)
    {
        var icon = new System.Windows.Media.Imaging.BitmapImage(
            new Uri("pack://application:,,,/SbPlus.Revit;component/Resources/icon-systembrowser.png"));

        var panel = application.CreateRibbonPanel("SystemBrowser+");
        var buttonData = new PushButtonData(
            "TogglePane",
            "SystemBrowser+",
            Assembly.GetExecutingAssembly().Location,
            typeof(TogglePaneCommand).FullName!);
        buttonData.LargeImage = icon;
        buttonData.Image = icon;
        panel.AddItem(buttonData);

        var extractData = new PushButtonData(
            "ExtractSystem",
            "Extract\nSystem",
            Assembly.GetExecutingAssembly().Location,
            typeof(ExtractSystemCommand).FullName!);
        extractData.LargeImage = icon;
        extractData.Image = icon;
        panel.AddItem(extractData);

        var symbolIcon = new System.Windows.Media.Imaging.BitmapImage(
            new Uri("pack://application:,,,/SbPlus.Revit;component/Resources/icon-symboleditor.png"));
        panel.AddItem(new PushButtonData(
            "SymbolEditor",
            "Symbol\nEditor",
            Assembly.GetExecutingAssembly().Location,
            typeof(SymbolEditorCommand).FullName!)
        {
            LargeImage = symbolIcon,
            Image = symbolIcon,
            ToolTip = "Make schematic symbols and tie the connectors of a family to them.",
            AvailabilityClassName = typeof(AlwaysAvailable).FullName,
        });
        DebugLog.Write("App", "Ribbon panel created");
    }
}
