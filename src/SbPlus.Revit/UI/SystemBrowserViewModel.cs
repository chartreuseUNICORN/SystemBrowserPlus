using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Msagl.Drawing;
#if !NETFRAMEWORK
using Nice3point.Revit.Toolkit.External;
#endif
using SbPlus.Core.Electrical;
using SbPlus.Core.Editing;
using SbPlus.Core.Inspection;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Selection;
using SbPlus.Core.Riser;
using SbPlus.Core.Serialization;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.Inspection;
using SbPlus.Revit.Settings;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.UI;

public sealed partial class SystemBrowserViewModel : ObservableObject
{
    private readonly SettingsStore? _settingsStore;
    private readonly ThemeService? _themeService;

    public event Action<bool>? ThemeChanged;
    public Func<int, byte[]?>? CaptureGraphFunc { get; set; }

    /// <summary>Runs an action while the drawing has its paper colors: exports are black on white in every theme.</summary>
    public Action<Action>? DrawOnPaper { get; set; }

    public SystemBrowserViewModel() { }

    public SystemBrowserViewModel(SettingsStore settingsStore, ThemeService themeService)
    {
        _settingsStore = settingsStore;
        _themeService = themeService;
        _userSettings = settingsStore.Current;

        settingsStore.SettingsChanged += OnSettingsChanged;
        themeService.ThemeChanged += OnRevitThemeChanged;
    }

    private void OnSettingsChanged()
    {
        if (_settingsStore is null) return;
        var symbolsOnly = ReferenceEquals(_userSettings, _settingsStore.Current);
        _userSettings = _settingsStore.Current;
        // Filling the flyout again drops edits that were not applied yet, so not for a saved symbol.
        if (IsSettingsOpen && !symbolsOnly)
            PopulateCategorySettings();
        if (_sourceGraph is not null)
        {
            _paramSnapshot.Clear();
            RefreshDisplayGraph($"Settings updated — {_sourceGraph.SystemTypeName}");
        }
    }

    private void OnRevitThemeChanged(bool isDark)
    {
        var effectiveDark = _themeService?.ShouldUseDarkMode(_userSettings?.ColorScheme ?? ColorSchemeMode.InheritFromRevit) ?? isDark;
        ThemeChanged?.Invoke(effectiveDark);
    }

    public void ApplyInitialTheme()
    {
        if (_themeService is null) return;
        var isDark = _themeService.ShouldUseDarkMode(_userSettings?.ColorScheme ?? ColorSchemeMode.InheritFromRevit);
        ThemeChanged?.Invoke(isDark);
    }

    // One round-trip builds the whole picker catalogue: piping + duct systems, plus one entry per
    // electrical panel (circuits are represented by their panel, not individually).
    private readonly AsyncRequestExternalEvent<List<SystemInfo>> _enumerateEvent =
        new(app =>
        {
            var doc = app.ActiveUIDocument?.Document;
            if (doc is null) return [];

            var catalogue = RevitSystemService.EnumerateSystems(doc)
                .Where(s => s.Discipline != Discipline.Electrical)
                .ToList();
            catalogue.AddRange(RevitSystemService.EnumeratePanelCatalogue(doc));
            return catalogue;
        });

    /// <summary>A graph with the model it was read from, because element ids repeat across open models.</summary>
    private sealed record Extracted(SystemGraph Graph, Document Document)
    {
        public static Extracted? From(Document? doc, Func<Document, SystemGraph?> extract) =>
            doc is not null && extract(doc) is { } graph ? new Extracted(graph, doc) : null;
    }

    private readonly AsyncRequestExternalEvent<List<long>, Extracted?> _extractSystemsEvent =
        new((app, systemIds) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return Extracted.From(doc, d => RevitSystemService.ExtractSystems(d, systemIds));
        });

    private readonly AsyncRequestExternalEvent<List<long>, Extracted?> _extractPanelsEvent =
        new((app, panelIds) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return Extracted.From(doc, d => RevitSystemService.ExtractElectricalPanels(d, panelIds));
        });

    private readonly AsyncRequestExternalEvent<List<long>, bool> _setSelectionEvent =
        new((app, elementIds) =>
        {
            var uidoc = app.ActiveUIDocument;
            uidoc?.Selection.SetElementIds(
                elementIds.Select(id => new ElementId(id)).ToList());
            return true;
        });

    private readonly AsyncRequestExternalEvent<(HashSet<long> Ids, Microsoft.Msagl.Drawing.Color Color)> _getSelectionEvent =
        new(app =>
        {
            // Options > Colors > Selection, which can change at any time.
            using var options = Autodesk.Revit.DB.ColorOptions.GetColorOptions();
            var color = options.SelectionColor is { IsValid: true } c
                ? new Microsoft.Msagl.Drawing.Color(c.Red, c.Green, c.Blue)
                : DefaultSelectionColor;

            var uidoc = app.ActiveUIDocument;
            if (uidoc is null) return ([], color);
            return (uidoc.Selection.GetElementIds().Select(id => id.Value).ToHashSet(), color);
        });

    private readonly AsyncRequestExternalEvent<List<(long ElementId, HashSet<string> ParamNames)>, Dictionary<long, Dictionary<string, string?>>> _readParamsEvent =
        new((app, items) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            if (doc is null) return new();

            var result = new Dictionary<long, Dictionary<string, string?>>();
            foreach (var (elemId, paramNames) in items)
            {
                var element = doc.GetElement(new ElementId(elemId));
                if (element is null) continue;

                var values = new Dictionary<string, string?>();
                foreach (var name in paramNames)
                {
                    var param = element.LookupParameter(name);
                    if (param is not null)
                    {
                        values[name] = param.StorageType == StorageType.String
                            ? param.AsString()
                            : param.AsValueString();
                    }
                    else
                    {
                        var typeId = element.GetTypeId();
                        if (typeId != ElementId.InvalidElementId)
                        {
                            var typeElem = doc.GetElement(typeId);
                            var typeParam = typeElem?.LookupParameter(name);
                            if (typeParam is not null)
                            {
                                values[name] = typeParam.StorageType == StorageType.String
                                    ? typeParam.AsString()
                                    : typeParam.AsValueString();
                            }
                        }
                    }
                }

                result[elemId] = values;
            }
            return result;
        });

    private readonly AsyncRequestExternalEvent<List<(string Category, long ElementId)>, Dictionary<string, HashSet<string>>> _readParamNamesEvent =
        new((app, items) =>
        {
            var result = new Dictionary<string, HashSet<string>>();
            var doc = app.ActiveUIDocument?.Document;
            if (doc is null) return result;

            foreach (var (category, elemId) in items)
            {
                var element = doc.GetElement(new ElementId(elemId));
                if (element is null) continue;

                var names = new HashSet<string>();
                foreach (Parameter p in element.Parameters)
                    if (p.Definition?.Name is { Length: > 0 } n) names.Add(n);

                var typeElem = doc.GetElement(element.GetTypeId());
                if (typeElem is not null)
                    foreach (Parameter p in typeElem.Parameters)
                        if (p.Definition?.Name is { Length: > 0 } n) names.Add(n);

                result[category] = names;
            }
            return result;
        });

    /// <summary>Pixels of a sheet image per unit of the drawing. 96 units are an inch on paper.</summary>
    private const int SheetScale = 4;

    /// <summary>Places a picture at the size it was drawn. Returns what to tell the user, or null.</summary>
    private readonly AsyncRequestExternalEvent<(string PngPath, double WidthFeet, double HeightFeet), string?> _captureToSheetEvent =
        new((app, picture) =>
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc is null) return "No active document";
            var doc = uidoc.Document;
            var view = doc.ActiveView;

            if (view is not ViewSheet sheet)
                return "Active view is not a sheet. Navigate to a sheet view first.";

            var paper = sheet.Outline; // before the image, which would count
            using var tx = new Transaction(doc, "SB+ Capture to Sheet");
            tx.Start();

            var options = new ImageTypeOptions(picture.PngPath, false, ImageTypeSource.Import);
            var imgType = ImageType.Create(doc, options);

            var placement = new ImagePlacementOptions(
                new XYZ(1.0, 1.0, 0.0),
                BoxPlacement.Center);
            var image = ImageInstance.Create(doc, sheet, imgType.Id, placement);
            // Revit goes by the resolution it reads in the file, which says nothing of the size on paper.
            image.LockProportions = true;
            image.Width = picture.WidthFeet;
            tx.Commit();

            var (width, height) = (paper.Max.U - paper.Min.U, paper.Max.V - paper.Min.V);
            // A sheet without a title block has no size.
            return width > 0 && height > 0 && (picture.WidthFeet > width || picture.HeightFeet > height)
                ? "Image placed at full size, which is larger than the sheet. Drag a corner to make it fit; symbols then get smaller too."
                : null;
        });

    private static readonly Dictionary<Discipline, IInspectDataProvider> InspectProviders = new();

    private readonly AsyncRequestExternalEvent<(long ElementId, Discipline Discipline, IReadOnlyDictionary<string, object?>? Metadata), InspectData?> _inspectDataEvent =
        new((app, arg) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            if (doc is null) return null;
            var element = doc.GetElement(new ElementId(arg.ElementId));
            if (element is null) return null;
            if (!InspectProviders.TryGetValue(arg.Discipline, out var provider)) return null;
            return provider.GetInspectData(element, doc, arg.Metadata);
        });

    private readonly AsyncRequestExternalEvent<(IReadOnlyList<IReadOnlyList<RunStop>> Runs, Discipline Discipline), List<RunReading>?> _inspectRunsEvent =
        new((app, arg) =>
        {
            if (app.ActiveUIDocument?.Document is not { } doc) return null;
            var domain = arg.Discipline == Discipline.Duct ? Domain.DomainHvac : Domain.DomainPiping;
            var readings = arg.Runs.Select(stops => RunInspector.Read(doc, stops, domain)).ToList();
            return readings.Any(r => r is null) ? null : readings.OfType<RunReading>().ToList();
        });

    private readonly AsyncRequestExternalEvent<IReadOnlyList<CircuitLine>, InspectData?> _inspectCircuitsEvent =
        new((app, lines) => app.ActiveUIDocument?.Document is { } doc ? CircuitInspector.Read(doc, lines) : null);

    // The model comes with the request, because another one can be active by now.
    private readonly AsyncRequestExternalEvent<(Document Document, IReadOnlyList<long> SystemIds), CriticalPathInfo?> _criticalPathEvent =
        new((_, arg) => arg.Document.IsValidObject ? RevitSystemService.ExtractCriticalPath(arg.Document, arg.SystemIds) : null);

    private readonly AsyncRequestExternalEvent<Document, List<InsertableType>> _listInsertableEvent =
        new((_, doc) => doc.IsValidObject ? InlineInserter.ListTypes(doc) : []);

    private readonly AsyncRequestExternalEvent<InsertRequest, InsertResult> _insertEvent =
        new((app, request) => app.ActiveUIDocument is { } uidoc
            ? InlineInserter.Insert(uidoc, request)
            : new InsertResult(false, "No active document."));

    private readonly AsyncRequestExternalEvent<EditRequest, InsertResult> _editEvent =
        new((app, request) => app.ActiveUIDocument is { } uidoc
            ? InlineInserter.Edit(uidoc, request)
            : new InsertResult(false, "No active document."));

    private List<InsertableType> _insertableTypes = [];
    private bool _insertInFlight;

    /// <summary>The model <see cref="_sourceGraph"/> was read from. Edits go there or nowhere.</summary>
    private Document? _sourceDocument;

    /// <summary>How often the shown model was closed, to notice that during a read.</summary>
    private int _closings;

    /// <summary>An insert's outcome, put back after the redraw it causes has written its own status.</summary>
    private string? _statusAfterRefresh;
    private bool _runPreviewInFlight;

    /// <summary>Whether the palette of components to drop on a run is open.</summary>
    [ObservableProperty] private bool _isInsertOpen;
    [ObservableProperty] private string _insertFilter = "";
    [ObservableProperty] private List<InsertableType> _listedInsertableTypes = [];

    [ObservableProperty] private ObservableCollection<SystemSelectionItemViewModel> _selectionItems = [];
    [ObservableProperty] private string _selectionSummary = "No systems selected";
    [ObservableProperty] private List<string> _availableSystemTypes = [];
    [ObservableProperty] private string? _selectedSystemType;
    [ObservableProperty] private Graph? _msaglGraph;
    [ObservableProperty] private bool _isLoading;

    public event Action<Graph?>? MsaglGraphUpdated;
    [ObservableProperty] private string _statusMessage = "Select Refresh to load systems";
    /// <summary>What the drawing marks for the elements selected in Revit; null for nothing.</summary>
    [ObservableProperty] private SelectionMarks? _markedSelection;
    internal static readonly Microsoft.Msagl.Drawing.Color DefaultSelectionColor = new(0, 59, 189);
    /// <summary>Revit's own selection colour, used for selected components and lines.</summary>
    [ObservableProperty] private Microsoft.Msagl.Drawing.Color _selectionColor = DefaultSelectionColor;
    [ObservableProperty] private bool _isInspectMode;
    [ObservableProperty] private InspectData? _currentInspectData;
    [ObservableProperty] private bool _showCriticalPath;
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private ColorSchemeMode _selectedColorScheme = ColorSchemeMode.InheritFromRevit;
    [ObservableProperty] private LayoutDirection _selectedLayoutDirection = LayoutDirection.SugiyamaLeftToRight;
    [ObservableProperty] private bool _autoProcessLayout = true;
    [ObservableProperty] private bool _riserLayout = true;
    [ObservableProperty] private bool _straightDucts = true;
    [ObservableProperty] private double _riserMinDrop = 3;
    [ObservableProperty] private double _riserEqualLengthPercent = 10;
    [ObservableProperty] private bool _compactLayout;
    [ObservableProperty] private bool _useComponentSymbols = true;
    [ObservableProperty] private SnapMode _selectedSnapMode = SnapMode.ConnectionPoints;
    [ObservableProperty] private double _runInLength;
    /// <summary>Blank means the per-user default folder.</summary>
    [ObservableProperty] private string _symbolFolder = "";
    [ObservableProperty] private string _symbolProblems = "";
    [ObservableProperty] private ObservableCollection<ComponentRuleItemViewModel> _componentRules = [];
    /// <summary>One fitting per line.</summary>
    [ObservableProperty] private string _shownFittings = "";
    [ObservableProperty] private bool _isElectricalGraph;
    [ObservableProperty] private LoadDepth _selectedLoadDepth;
    [ObservableProperty] private SpareDisplay _selectedSpareDisplay;
    [ObservableProperty] private bool _arrangeByCircuit = true;
    [ObservableProperty] private SlotOrder _selectedSlotOrder;
    [ObservableProperty] private OneLineDetail _selectedOneLineDetail;
    [ObservableProperty] private BoardOutline _selectedBoardOutline;
    [ObservableProperty] private string _selectedBreaker = "";
    [ObservableProperty] private IReadOnlyList<string> _breakers = [];
    [ObservableProperty] private string _breakerLabel = "";
    [ObservableProperty] private ObservableCollection<CategorySettingsItemViewModel> _categorySettings = [];

    public IReadOnlyList<ColorSchemeMode> ColorSchemeModes { get; } = Enum.GetValues<ColorSchemeMode>().ToList();
    public IReadOnlyList<SnapMode> SnapModes { get; } = Enum.GetValues<SnapMode>().ToList();
    /// <summary>The plumbing riser, the electrical one-line and the duct layout are left out: they are only ever chosen automatically.</summary>
    public IReadOnlyList<LayoutDirection> LayoutDirections { get; } =
        Enum.GetValues<LayoutDirection>().Where(d => d is not (LayoutDirection.PlumbingRiser or LayoutDirection.ElectricalOneLine
            or LayoutDirection.DuctTree)).ToList();
    public IReadOnlyList<LoadDepth> LoadDepths { get; } = Enum.GetValues<LoadDepth>().ToList();
    public IReadOnlyList<SpareDisplay> SpareDisplays { get; } = Enum.GetValues<SpareDisplay>().ToList();
    public IReadOnlyList<OneLineDetail> OneLineDetails { get; } = Enum.GetValues<OneLineDetail>().ToList();
    public IReadOnlyList<BoardOutline> BoardOutlines { get; } = Enum.GetValues<BoardOutline>().ToList();
    public IReadOnlyList<SlotOrder> SlotOrders { get; } = Enum.GetValues<SlotOrder>().ToList();

    private readonly SystemSelectionSet _selection = new([]);
    private DispatcherTimer? _selectionDebounceTimer;
    private static readonly TimeSpan SelectionDebounce = TimeSpan.FromMilliseconds(300);

    // Live refresh: a burst of Revit transactions is folded into one re-extraction. While the pane
    // is hidden the change is only remembered, so a closed pane costs nothing on a large model.
    private static readonly TimeSpan ModelChangeDebounce = TimeSpan.FromMilliseconds(500);
    private DispatcherTimer? _modelChangeTimer;
    private bool _modelChangePending;
    private bool _systemListStale;
    private bool _isPaneVisible;
    private HashSet<long> _displayedIds = [];

    /// <summary>True while a graph is being replaced by a newer version of the same systems, so the
    /// pane should keep the current pan and zoom.</summary>
    public bool KeepViewOnUpdate { get; private set; }

    private List<SystemInfo> _allSystems = [];
    private ElementIdMap? _elementIdMap;
    /// <summary>Everything extracted, before folding, prepared for the drawing (see <see cref="Adopt"/>). The display
    /// graph is made from it whenever a setting changes, and Edit and Inspect look lines up in it.</summary>
    private SystemGraph? _sourceGraph;
    /// <summary>The root as extracted; another layout may start there.</summary>
    private string? _extractedRoot;
    /// <summary>The graph actually rendered: <see cref="_sourceGraph"/>, or its compacted form.</summary>
    private SystemGraph? _currentGraph;
    private UserSettings? _userSettings;
    internal volatile bool SuppressNextModelSync;
    private HashSet<long> _lastKnownSelection = [];
    /// <summary>Like <see cref="_lastKnownSelection"/>, but a new drawing does not reset it. Null until a selection is read for an open system.</summary>
    private HashSet<long>? _lastRevitSelection;

    /// <summary>Something else was selected in Revit, and is marked now. Not raised when only the drawing changed.</summary>
    public event Action<SelectionMarks?>? RevitSelectionChanged;
    private bool _isPolling;
    private DispatcherTimer? _selectionPollTimer;
    private Dictionary<long, Dictionary<string, string?>> _paramSnapshot = new();
    private bool _isPollingParams;
    private string _lastParamMissLog = "";
    private DispatcherTimer? _paramPollTimer;
    private string? _inspectKey;
    private Func<Task<Action?>>? _pendingInspect;
    private bool _isLoadingInspect;
    /// <summary>The runs behind the inspected line, and where on them the pointer is.</summary>
    private IReadOnlyList<RunReading>? _inspectedRuns;
    private IReadOnlyList<DropCandidate> _inspectedSpots = [];

    // Invariant: at most ONE enumerate/extract round-trip is in flight at a time.
    // Nice3point's AsyncRequestExternalEvent<TArg,TResult> holds a single argument and a single
    // TaskCompletionSource, so a second RaiseAsync while one is pending overwrites both and orphans
    // the first await — its finally (which resets IsLoading) never runs, and the panel sticks on
    // "Extracting…". So the load path and the extract path share one in-flight flag: a request that
    // arrives while either is running only sets its latch and returns, and the running operation
    // re-runs the latched work exactly once from its finally, against the CURRENT checked ids.
    // ClearSelection / OnDocumentClosing drop the latches — there is nothing left to extract.
    private bool _revitRequestInFlight;
    private bool _loadRerunRequested;
    private bool _extractRerunRequested;
    private bool _drainingRerun;

    /// <summary>Asked for from Revit (<see cref="ShowSystemsAsync"/>), waiting for the next loaded catalogue.</summary>
    private SystemChoice? _systemsToShow;
    /// <summary>Goes behind the status of the drawing it belongs to.</summary>
    private string _showNote = "";

    public event Action<Dictionary<string, string>>? NodeLabelsChanged;

    /// <summary>Text inside these nodes' symbols changed; they need a redraw but no new layout.</summary>
    public event Action<IReadOnlyList<string>>? SymbolTextsChanged;

    private LabelDef LabelOf(SysNode node, DisciplineSettings? settings) =>
        (MsaglGraph?.FindNode(node.Id) is { } drawn ? SymbolPlacement.Of(drawn)?.OwnLabel : null)
        ?? EffectiveConfigResolver.Resolve(node.Kind, node.Category, settings).Label;

    /// <summary>Every parameter shown on a node: in its label, and in the text slots of its symbol.</summary>
    private List<string> DisplayedParameters(SysNode node, LabelDef label)
    {
        var formats = new List<string> { label.Format };
        if (label.FallbackFormat is not null) formats.Add(label.FallbackFormat);
        if (MsaglGraph?.FindNode(node.Id) is { } drawn && SymbolPlacement.Of(drawn)?.Glyph is { } glyph)
            formats.AddRange(glyph.Texts.Select(t => t.Format));
        return formats.SelectMany(LabelResolver.ExtractParameterNames).Distinct().ToList();
    }

    private DisciplineSettings? GetCurrentDisciplineSettings() =>
        _currentGraph is not null ? _userSettings?.GetDiscipline(_currentGraph.Discipline) : null;

    public void StartSelectionPolling()
    {
        if (_selectionPollTimer is not null) return;
        _selectionPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _selectionPollTimer.Tick += async (_, _) => await PollSelectionAsync();
        _selectionPollTimer.Start();
    }

    public void StopSelectionPolling()
    {
        _selectionPollTimer?.Stop();
        _selectionPollTimer = null;
    }

    public void StartParameterPolling()
    {
        if (_paramPollTimer is not null) return;
        _paramPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _paramPollTimer.Tick += async (_, _) => await PollParametersAsync();
        _paramPollTimer.Start();
    }

    public void StopParameterPolling()
    {
        _paramPollTimer?.Stop();
        _paramPollTimer = null;
    }

    [RelayCommand]
    private async Task LoadSystemsAsync()
    {
        DebugLog.Write("VM", $"LoadSystemsAsync: IsLoading={IsLoading}, inFlight={_revitRequestInFlight}, thread={Environment.CurrentManagedThreadId}");
        if (_revitRequestInFlight)
        {
            _loadRerunRequested = true;
            DebugLog.Write("VM", "LoadSystemsAsync: request in flight — latched a reload");
            return;
        }

        _revitRequestInFlight = true;
        IsLoading = true;
        StatusMessage = "Loading systems…";
        try
        {
            DebugLog.Write("VM", "LoadSystemsAsync: calling _enumerateEvent.RaiseAsync()");
            _allSystems = await _enumerateEvent.RaiseAsync();
            DebugLog.Write("VM", $"LoadSystemsAsync: got {_allSystems.Count} systems, thread={Environment.CurrentManagedThreadId}");

            _selection.ReplaceSystems(_allSystems);
            AvailableSystemTypes = _selection.AvailableTypes.ToList();

            DebugLog.Write("VM", $"LoadSystemsAsync: {AvailableSystemTypes.Count} types: [{string.Join(", ", AvailableSystemTypes)}]");

            if (_selection.TypeFilter is null && AvailableSystemTypes.Count > 0)
            {
                DebugLog.Write("VM", $"LoadSystemsAsync: auto-selecting first type: {AvailableSystemTypes[0]}");
                _selection.TypeFilter = AvailableSystemTypes[0];
            }

            // When another load is latched, this catalogue may be too old to know the systems.
            var shown = _systemsToShow is not null && !_loadRerunRequested ? ApplySystemsToShow() : (bool?)null;

            // Mirror the model's filter onto the bound property; nothing is auto-checked.
            SelectedSystemType = _selection.TypeFilter;
            RebuildSelectionItems();

            StatusMessage = shown == false
                ? "The selected systems are not in the list of systems"
                : _selection.CheckedIds.Count > 0
                    ? $"{_allSystems.Count} systems loaded"
                    : $"{_allSystems.Count} systems loaded — check systems to display";
        }
        catch (Exception ex)
        {
            _systemsToShow = null;
            DebugLog.Write("VM", $"LoadSystemsAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            _revitRequestInFlight = false;
            IsLoading = false;
            DebugLog.Write("VM", "LoadSystemsAsync: done");
            await DrainLatchedRequestsAsync();
        }
    }

    /// <summary>
    /// Checks these systems instead of the current ones and draws them. The list of systems is read again
    /// first, because the pane may never have been open, or may still have the systems of another document.
    /// </summary>
    public Task ShowSystemsAsync(SystemChoice systems)
    {
        DebugLog.Write("VM", $"ShowSystemsAsync: {systems.Discipline} [{string.Join(", ", systems.SystemIds)}]");
        _selectionDebounceTimer?.Stop();
        _systemsToShow = systems;
        return LoadSystemsAsync();
    }

    /// <summary>Returns false when the catalogue has none of the systems. Otherwise the drawing follows at the
    /// end of the running load, see <see cref="DrainLatchedRequestsAsync"/>.</summary>
    private bool ApplySystemsToShow()
    {
        var systems = _systemsToShow!;
        _systemsToShow = null;

        if (_selection.CheckOnly(systems.SystemIds) == 0) return false;

        _showNote = systems.LeftOut.Count == 0
            ? ""
            : $". The selection also has {string.Join(" and ", systems.LeftOut.Select(d => d.ToString().ToLowerInvariant()))} systems";
        _extractRerunRequested = true;
        return true;
    }

    public void OnPaneVisibleChanged(bool isVisible)
    {
        _isPaneVisible = isVisible;
        if (isVisible && _modelChangePending)
            RestartModelChangeDebounce();
    }

    /// <summary>Called on every Revit commit, undo and redo. Runs inside a Revit event, so it only
    /// decides whether the change matters and schedules the refresh.</summary>
    public void OnModelChanged(ModelChange change)
    {
        if (change.AddedSystems || _allSystems.Any(s => change.DeletedIds.Contains(s.SystemId)))
            _systemListStale = true;

        // The displayed systems themselves count too: re-assigning a circuit or a pipe changes the
        // system without necessarily touching an element that is drawn.
        var touchesGraph = _displayedIds.Count > 0
            && (change.AddedMepElements
                || change.ChangedIds.Any(_displayedIds.Contains)
                || (_sourceGraph is not null && _sourceGraph.SystemIds.Any(change.ChangedIds.Contains))
                // Riser drawings show the names and heights of the levels.
                || (_sourceGraph is not null && _sourceGraph.Levels.Any(l => change.ChangedIds.Contains(l.ElementId)))
                || (_elementIdMap is not null
                    && change.ChangedIds.Concat(change.DeletedIds)
                        .Any(id => _elementIdMap.TryGetGraphIds(id, out _))));

        if (!touchesGraph && !_systemListStale) return;

        _modelChangePending = true;
        if (_isPaneVisible)
            RestartModelChangeDebounce();
    }

    private void RestartModelChangeDebounce()
    {
        if (_modelChangeTimer is null)
        {
            _modelChangeTimer = new DispatcherTimer { Interval = ModelChangeDebounce };
            _modelChangeTimer.Tick += async (_, _) =>
            {
                // Leave the timer running while another request is in flight; the next tick retries.
                if (_revitRequestInFlight) return;
                _modelChangeTimer!.Stop();
                await RefreshAfterModelChangeAsync();
            };
        }

        _modelChangeTimer.Stop();
        _modelChangeTimer.Start();
    }

    private async Task RefreshAfterModelChangeAsync()
    {
        if (!_modelChangePending) return;
        _modelChangePending = false;

        if (_systemListStale)
        {
            _systemListStale = false;
            await LoadSystemsAsync();
        }

        if (_displayedIds.Count > 0)
            await ExtractAndDisplaySelectedAsync(quiet: true);
    }

    /// <summary>
    /// Runs whatever was latched while a round-trip was in flight, one at a time, until nothing is
    /// pending. Only the outermost caller drains (the nested calls' own finally blocks return
    /// immediately), so re-runs iterate here instead of recursing.
    /// </summary>
    private async Task DrainLatchedRequestsAsync()
    {
        if (_drainingRerun) return;
        _drainingRerun = true;
        try
        {
            while (_extractRerunRequested || _loadRerunRequested)
            {
                if (_extractRerunRequested)
                {
                    _extractRerunRequested = false;
                    DebugLog.Write("VM", "DrainLatchedRequests: re-running extraction");
                    await ExtractAndDisplaySelectedAsync();
                }
                else
                {
                    _loadRerunRequested = false;
                    DebugLog.Write("VM", "DrainLatchedRequests: re-running load");
                    await LoadSystemsAsync();
                }
            }
        }
        finally
        {
            _drainingRerun = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        DebugLog.Write("VM", $"RefreshAsync: checked={_selection.CheckedIds.Count}, SelectedSystemType={SelectedSystemType ?? "(null)"}");
        if (_selection.CheckedIds.Count > 0)
            await ExtractAndDisplaySelectedAsync();
        else
            await LoadSystemsAsync();
    }

    // The type filter only changes which systems are LISTED. Checked systems persist across it,
    // so changing the filter never triggers an extraction.
    partial void OnSelectedSystemTypeChanged(string? value)
    {
        DebugLog.Write("VM", $"OnSelectedSystemTypeChanged: {value ?? "(null)"}, thread={Environment.CurrentManagedThreadId}");
        _selection.TypeFilter = value;
        RebuildSelectionItems();
    }

    private void RebuildSelectionItems()
    {
        var items = new ObservableCollection<SystemSelectionItemViewModel>();
        foreach (var system in _selection.Listed)
        {
            var item = new SystemSelectionItemViewModel(system);
            item.SetCheckedSilently(_selection.IsChecked(system.SystemId));
            item.CheckedChanged = OnSelectionItemToggled;
            items.Add(item);
        }

        SelectionItems = items;
        SelectionSummary = _selection.Summary;
    }

    /// <summary>Pushes the model's checked state back onto every listed item without re-entering
    /// <see cref="OnSelectionItemToggled"/> (used after cross-discipline clears and bulk commands).</summary>
    private void MirrorCheckedState()
    {
        foreach (var item in SelectionItems)
            item.SetCheckedSilently(_selection.IsChecked(item.System.SystemId));
    }

    private void OnSelectionItemToggled(SystemSelectionItemViewModel item)
    {
        var change = _selection.Toggle(item.System.SystemId);
        DebugLog.Write("VM", $"Toggle {item.System.Name} (Id:{item.System.SystemId}): changed={change.Changed}, nowChecked={change.NowChecked}, clearedOtherDiscipline={change.ClearedOtherDiscipline}");

        MirrorCheckedState();
        SelectionSummary = _selection.Summary;
        RestartSelectionDebounce();
    }

    /// <summary>Coalesces a burst of checkbox clicks into a single extraction.</summary>
    private void RestartSelectionDebounce()
    {
        if (_selectionDebounceTimer is null)
        {
            _selectionDebounceTimer = new DispatcherTimer { Interval = SelectionDebounce };
            _selectionDebounceTimer.Tick += (_, _) =>
            {
                _selectionDebounceTimer!.Stop();
                _ = ExtractAndDisplaySelectedAsync();
            };
        }

        _selectionDebounceTimer.Stop();
        _selectionDebounceTimer.Start();
    }

    [RelayCommand]
    private void CheckAllListed()
    {
        var added = _selection.CheckAllListed();
        DebugLog.Write("VM", $"CheckAllListed: added={added}, checked={_selection.CheckedIds.Count}");
        MirrorCheckedState();
        SelectionSummary = _selection.Summary;
        RestartSelectionDebounce();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        DebugLog.Write("VM", "ClearSelection");
        _selection.Clear();
        MirrorCheckedState();
        SelectionSummary = _selection.Summary;
        _selectionDebounceTimer?.Stop();
        _extractRerunRequested = false;
        ClearGraph("Check systems to display");
    }

    public async Task OnGraphSelectionChanged(string[] selectedNodeIds)
    {
        if (_elementIdMap is null) return;

        var elementIds = _elementIdMap.GetElementIds(selectedNodeIds).Distinct().ToList();
        if (elementIds.Count == 0) return;

        SuppressNextModelSync = true;
        await _setSelectionEvent.RaiseAsync(elementIds);
    }

    [RelayCommand]
    private void ToggleInspectMode()
    {
        IsInspectMode = !IsInspectMode;
        if (!IsInspectMode)
        {
            ResetInspect();
        }
    }

    [RelayCommand]
    private void CaptureToFile()
    {
        if (MsaglGraph is null) return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Graph Image",
            Filter = "PNG Image|*.png|SVG Image|*.svg",
            FileName = _currentGraph?.SystemTypeName ?? "graph",
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            CaptureClean(() =>
            {
                if (dlg.FileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                    SaveAsSvg(dlg.FileName);
                else
                    SaveAsPng(dlg.FileName);
            });

            StatusMessage = $"Saved to {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Save failed: {ex.Message}";
        }
    }

    private void SaveAsSvg(string path)
    {
        var svg = RiserSvg.InsertBehind(GraphSvg.Write(MsaglGraph!), MsaglGraph!);
        var labels = new StringBuilder(RiserDiagram.Of(MsaglGraph!) is { } riser ? RiserSvg.InFront(riser) : "");
        labels.Append(FlowArrows.Svg(MsaglGraph!));
        labels.Append(SymbolSvg.Render(MsaglGraph!));
        foreach (var node in MsaglGraph!.Nodes)
        {
            if (SymbolPlacement.Of(node)?.Glyph is not null) continue;
            var labelText = node.LabelText?.Trim();
            if (labelText is null or "" || labelText == " ") continue;
            if (node.GeometryNode is null) continue;

            var cx = node.GeometryNode.BoundingBox.Center.X;
            var cy = -node.GeometryNode.BoundingBox.Center.Y;
            var lines = labelText.Split('\n');

            if (lines.Length == 1)
            {
                labels.Append(CultureInfo.CurrentCulture, $"    <text x=\"{cx:F2}\" y=\"{cy:F2}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"12\" fill=\"#000000\">{XmlEscape(lines[0])}</text>\n");
            }
            else
            {
                var lineH = 14.0;
                var startDy = -(lines.Length - 1) * lineH / 2.0;
                labels.Append(CultureInfo.CurrentCulture, $"    <text x=\"{cx:F2}\" y=\"{cy:F2}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"12\" fill=\"#000000\">");
                for (int i = 0; i < lines.Length; i++)
                {
                    var dy = i == 0 ? startDy : lineH;
                    labels.Append(CultureInfo.CurrentCulture, $"<tspan x=\"{cx:F2}\" dy=\"{dy:F2}\">{XmlEscape(lines[i])}</tspan>");
                }
                labels.Append("</text>\n");
            }
        }

        var insertPos = svg.LastIndexOf("  </g>");
        if (insertPos >= 0)
            svg = svg.Insert(insertPos, labels.ToString());

        File.WriteAllText(path, svg);
    }

    private static string XmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private void SaveAsPng(string path)
    {
        var bytes = CaptureGraphFunc?.Invoke(4);
        if (bytes is null) throw new InvalidOperationException("No graph to capture.");
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Takes a picture with the selection marks and the dark theme off: they are for the screen only.</summary>
    private void CaptureClean(Action capture)
    {
        var marks = MarkedSelection;
        MarkedSelection = null;
        try
        {
            if (DrawOnPaper is { } onPaper) onPaper(capture);
            else capture();
        }
        finally
        {
            MarkedSelection = marks;
        }
    }

    [RelayCommand]
    private async Task CaptureToSheetAsync()
    {
        if (MsaglGraph is null) return;

        byte[]? bytes = null;
        CaptureClean(() => bytes = CaptureGraphFunc?.Invoke(SheetScale));
        if (bytes is null)
        {
            StatusMessage = "No graph to capture.";
            return;
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"SbPlus_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(tempPath, bytes);

        var frame = System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(bytes));

        StatusMessage = "Inserting on sheet…";
        try
        {
            var message = await _captureToSheetEvent.RaiseAsync((tempPath, FeetOf(frame.PixelWidth), FeetOf(frame.PixelHeight)));
            StatusMessage = message ?? "Image placed on sheet at full size";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Sheet capture failed: {ex.Message}";
        }

        static double FeetOf(int pixels) => pixels / (double)SheetScale / PaperLength.UnitsPerInch / 12;
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        if (IsSettingsOpen)
            PopulateCategorySettings();
    }

    // All flyout edits (color scheme, layout, category overrides) are staged in the
    // ViewModel and only persisted + applied here. Closing the flyout without Apply
    // discards them — PopulateCategorySettings re-seeds from persisted settings.
    [RelayCommand]
    private void ApplySettings()
    {
        if (_settingsStore is null || _userSettings is null) return;

        var updated = _userSettings with
        {
            ColorScheme = SelectedColorScheme,
            SymbolFolder = string.IsNullOrWhiteSpace(SymbolFolder) ? null : SymbolFolder.Trim(),
        };

        if (_settingsDiscipline is { } discipline)
        {
            var ds = _userSettings.GetDiscipline(discipline);
            var overrides = new Dictionary<string, CategorySymbolConfig>(ds.CategoryOverrides);

            foreach (var item in CategorySettings)
            {
                var config = new CategorySymbolConfig
                {
                    Shape = item.SelectedShape,
                    LabelFormat = string.IsNullOrWhiteSpace(item.LabelFormat) ? null : item.LabelFormat,
                    InspectFormat = string.IsNullOrWhiteSpace(item.InspectFormat) ? null : item.InspectFormat,
                };

                if (config.Shape is null && config.LabelFormat is null && config.InspectFormat is null
                    && config.FillColor is null && config.OutlineColor is null && config.LabelFallbackFormat is null)
                    overrides.Remove(item.CategoryName);
                else
                    overrides[item.CategoryName] = config;
            }

            var newDs = ds with
            {
                CategoryOverrides = overrides,
                Layout = SelectedLayoutDirection,
                AutoProcessLayout = AutoProcessLayout,
                RiserLayout = RiserLayout,
                StraightDucts = StraightDucts,
                RiserMinDrop = RiserMinDrop,
                RiserEqualLengthPercent = RiserEqualLengthPercent,
                CompactLayout = CompactLayout,
                UseComponentSymbols = UseComponentSymbols,
                Snap = SelectedSnapMode,
                RunInLength = RunInLength,
                ComponentRules = ComponentRules.Select(r => r.ToRule()).Where(r => r.Match.Length > 0).ToList(),
                ShownFittings = ReadShownFittings(discipline),
                OneLine = ds.OneLine with
                {
                    Depth = SelectedLoadDepth,
                    Spares = SelectedSpareDisplay,
                    ArrangeByCircuit = ArrangeByCircuit,
                    SlotOrder = SelectedSlotOrder,
                    Detail = SelectedOneLineDetail,
                    Outline = SelectedBoardOutline,
                    Breaker = SelectedBreaker is { Length: > 0 } breaker ? breaker : ds.OneLine.Breaker,
                    BreakerLabel = BreakerLabel ?? "",
                },
            };
            var disciplines = new Dictionary<Discipline, DisciplineSettings>(_userSettings.Disciplines)
            {
                [discipline] = newDs
            };
            updated = updated with { Disciplines = disciplines };
        }

        _settingsStore.Update(updated);

        var isDark = _themeService?.ShouldUseDarkMode(SelectedColorScheme) ?? false;
        ThemeChanged?.Invoke(isDark);
    }

    /// <summary>The list as typed, or null when it is the default one, so that a better default still arrives.</summary>
    private List<string>? ReadShownFittings(Discipline discipline)
    {
        var typed = (ShownFittings ?? "").Split('\n', ',').Select(f => f.Trim()).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return typed.SequenceEqual(SbPlus.Core.Layout.ShownFittings.DefaultFor(discipline), StringComparer.OrdinalIgnoreCase) ? null : typed;
    }

    [RelayCommand]
    private void AddComponentRule() => ComponentRules.Add(new ComponentRuleItemViewModel(Symbols));

    private SymbolCatalog Symbols => _settingsStore?.Symbols ?? SymbolCatalog.BuiltIn;

    [RelayCommand]
    private void OpenSymbolFolder()
    {
        if (_settingsStore is null) return;
        try
        {
            var folder = _settingsStore.PrepareSymbolFolder();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Symbol folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RemoveComponentRule(ComponentRuleItemViewModel? rule)
    {
        if (rule is not null) ComponentRules.Remove(rule);
    }

    /// <summary>The discipline whose settings are in the flyout. Apply writes them there. Null for none.</summary>
    private Discipline? _settingsDiscipline;

    private void PopulateCategorySettings()
    {
        // Set even when no graph is shown, because Apply writes them back either way.
        SymbolFolder = _userSettings?.SymbolFolder ?? "";
        SelectedColorScheme = _userSettings?.ColorScheme ?? ColorSchemeMode.InheritFromRevit;
        PopulateDisciplineSettings();
    }

    /// <summary>Fills in what belongs to the discipline of the drawing.</summary>
    private void PopulateDisciplineSettings()
    {
        CategorySettings.Clear();
        _settingsDiscipline = null;
        var fileProblems = Symbols.Problems.Concat(_settingsStore?.Problems ?? []).ToList();
        SymbolProblems = string.Join("\n", fileProblems);
        if (_currentGraph is null || _userSettings is null) return;

        var discipline = _currentGraph.Discipline;
        _settingsDiscipline = discipline;
        var ds = _userSettings.GetDiscipline(discipline);
        SelectedLayoutDirection = ds.Layout;
        AutoProcessLayout = ds.AutoProcessLayout;
        RiserLayout = ds.RiserLayout;
        StraightDucts = ds.StraightDucts;
        RiserMinDrop = ds.RiserMinDrop;
        RiserEqualLengthPercent = ds.RiserEqualLengthPercent;
        CompactLayout = ds.CompactLayout;
        UseComponentSymbols = ds.UseComponentSymbols;
        SelectedSnapMode = ds.Snap;
        RunInLength = ds.RunInLength;
        ComponentRules = new(ds.ComponentRules.Select(r => ComponentRuleItemViewModel.From(r, Symbols)));
        ShownFittings = string.Join(Environment.NewLine, ds.ShownFittings ?? SbPlus.Core.Layout.ShownFittings.DefaultFor(discipline));
        SymbolProblems = string.Join("\n", fileProblems.Concat(ds.ComponentRules
            .Where(r => r.Symbol is not null && !Symbols.Contains(r.Symbol))
            .Select(r => $"Rule \"{r.Match}\": there is no symbol called {r.Symbol}")));
        IsElectricalGraph = discipline == Discipline.Electrical;
        SelectedLoadDepth = ds.OneLine.Depth;
        SelectedSpareDisplay = ds.OneLine.Spares;
        ArrangeByCircuit = ds.OneLine.ArrangeByCircuit;
        SelectedSlotOrder = ds.OneLine.SlotOrder;
        SelectedOneLineDetail = ds.OneLine.Detail;
        SelectedBoardOutline = ds.OneLine.Outline;
        // The chosen one stays listed when its file is missing, so that Apply does not forget it.
        Breakers = new[] { nameof(SymbolKind.CircuitBreaker), nameof(SymbolKind.CircuitBreakerSquare), ds.OneLine.Breaker }
            .Concat(Symbols.CustomNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SelectedBreaker = ds.OneLine.Breaker;
        BreakerLabel = ds.OneLine.BreakerLabel;

        // Categories come from the SOURCE graph: in compact mode the pipe/fitting nodes are
        // folded into edges, but their overrides still drive how those runs are labelled.
        var sourceNodes = (_sourceGraph ?? _currentGraph).Nodes;

        var categories = sourceNodes
            .Where(n => n.Category is not null)
            .Select(n => n.Category!)
            .Distinct()
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var cat in categories)
        {
            ds.CategoryOverrides.TryGetValue(cat, out var existing);
            var nodeKind = sourceNodes
                .FirstOrDefault(n => n.Category == cat)?.Kind ?? NodeKind.Equipment;
            var defaultConfig = NodeSymbolCatalog.Get(nodeKind);
            var item = new CategorySettingsItemViewModel
            {
                CategoryName = cat,
                SelectedShape = existing?.Shape,
                LabelFormat = existing?.LabelFormat,
                InspectFormat = existing?.InspectFormat,
                DefaultLabelPattern = defaultConfig.Label.Format,
            };
            CategorySettings.Add(item);
        }

        _ = FetchAvailableParamsAsync();
    }

    private async Task FetchAvailableParamsAsync()
    {
        if (_currentGraph is null || CategorySettings.Count == 0) return;
        try
        {
            var sourceNodes = (_sourceGraph ?? _currentGraph).Nodes;
            var items = new List<(string Category, long ElementId)>();
            foreach (var cs in CategorySettings)
            {
                var node = sourceNodes.FirstOrDefault(n => n.Category == cs.CategoryName);
                if (node is not null)
                    items.Add((cs.CategoryName, node.ElementId));
            }
            if (items.Count == 0) return;

            var result = await _readParamNamesEvent.RaiseAsync(items);
            foreach (var item in CategorySettings)
                if (result.TryGetValue(item.CategoryName, out var names))
                    item.AvailableParams = names;
        }
        catch (Exception ex)
        {
            DebugLog.Write("Settings", $"FetchAvailableParams failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ToggleCriticalPathAsync()
    {
        if (_sourceGraph is not { Discipline: Discipline.Duct or Discipline.Piping } graph || _sourceDocument is not { } document)
        {
            ShowCriticalPath = false;
            return;
        }

        ShowCriticalPath = !ShowCriticalPath;

        // An extraction also reads the critical path, through the same single-slot event, so the
        // two must never overlap. The latched extraction picks up the new toggle state.
        if (_revitRequestInFlight)
        {
            _extractRerunRequested = true;
            return;
        }

        if (ShowCriticalPath)
        {
            _revitRequestInFlight = true;
            StatusMessage = "Extracting critical path…";
            try
            {
                var cpInfo = await _criticalPathEvent.RaiseAsync((document, graph.SystemIds));
                if (_sourceGraph is null || ClearIfClosed(document)) return;

                _sourceGraph = _sourceGraph with { CriticalPath = cpInfo };
                RefreshDisplayGraph(_sourceGraph.SystemTypeName);
                StatusMessage = cpInfo is not null
                    ? $"Critical path: {cpInfo.ElementIds.Count} elements"
                    : "No critical path data available";
            }
            catch (Exception ex)
            {
                DebugLog.Write("VM", $"ToggleCriticalPath ERROR: {ex}");
                if (ClearIfClosed(document)) return;
                StatusMessage = $"Critical path error: {ex.Message}";
                ShowCriticalPath = false;
            }
            finally
            {
                _revitRequestInFlight = false;
                await DrainLatchedRequestsAsync();
            }
        }
        else
        {
            _sourceGraph = _sourceGraph with { CriticalPath = null };
            RefreshDisplayGraph(_sourceGraph.SystemTypeName);
        }
    }

    [RelayCommand]
    private async Task ToggleInsertAsync()
    {
        if (IsInsertOpen)
        {
            IsInsertOpen = false;
            return;
        }

        if (_sourceGraph?.Discipline is not (Discipline.Piping or Discipline.Duct) || _sourceDocument is not { } document)
        {
            OnPropertyChanged(nameof(IsInsertOpen)); // un-press the toggle
            StatusMessage = "Show a piping or duct system first. Components go into pipe and duct.";
            return;
        }

        try
        {
            _insertableTypes = await _listInsertableEvent.RaiseAsync(document);
            if (!IsDrawn(document)) return; // it was closed, or another model was drawn meanwhile
            FilterInsertableTypes();
            IsInsertOpen = true;
            StatusMessage = ListedInsertableTypes.Count > 0 || InsertFilter.Length > 0
                ? "Drag from the list onto a line to add, or onto a component to swap it"
                : "No accessories or inline equipment for this system are loaded in this model";
        }
        catch (Exception ex)
        {
            DebugLog.Write("Insert", $"Listing types failed: {ex}");
            StatusMessage = $"Could not list components: {ex.Message}";
        }
    }

    partial void OnInsertFilterChanged(string value) => FilterInsertableTypes();

    private void FilterInsertableTypes() =>
        ListedInsertableTypes = _insertableTypes
            .Where(t => t.Discipline is null || t.Discipline == _sourceGraph?.Discipline)
            .Where(t => t.Display.Contains(InsertFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>The runs a drop on a drawn line can mean; see <see cref="DropResolver.OnEdge"/>.</summary>
    public IReadOnlyList<DropCandidate> ResolveDropOnEdge(string drawnFromId, string drawnToId, double fraction) =>
        _sourceGraph is null || _currentGraph is null
            ? []
            : DropResolver.OnEdge(_sourceGraph, _currentGraph, drawnFromId, drawnToId, fraction);

    public DropCandidate? ResolveDropOnNode(string nodeId) =>
        _sourceGraph is null ? null : DropResolver.OnNode(_sourceGraph, nodeId);

    /// <summary>
    /// The model behind the drawing. Take it when an edit starts, at the press of the button or when a menu
    /// opens, and hand it back with the edit: node ids are element ids, and those repeat across models.
    /// </summary>
    public Document? DrawnModel => _sourceDocument;

    private Task RefuseReplaced()
    {
        StatusMessage = "Nothing changed: the drawing was replaced before the edit was finished. Start it again.";
        return Task.CompletedTask;
    }

    /// <summary>Selects a run in Revit, so the user can tell parallel runs apart before choosing.</summary>
    public async Task PreviewRunAsync(Document? model, ConductorRun run)
    {
        // The selection event holds one request at a time; skipping a hover is harmless.
        if (_runPreviewInFlight || !IsDrawn(model)) return;
        _runPreviewInFlight = true;
        try
        {
            var ids = StopsOf(run)?.Skip(1).SkipLast(1).Select(s => s.ElementId).Distinct().ToList();
            if (ids is { Count: > 0 })
                await _setSelectionEvent.RaiseAsync(ids);
        }
        finally
        {
            _runPreviewInFlight = false;
        }
    }

    /// <param name="model">The <see cref="DrawnModel"/> the edit was started in, as for the other edits.</param>
    public Task InsertAsync(Document? model, InsertableType type, DropCandidate drop)
    {
        if (!IsDrawn(model) || _sourceGraph is not { } graph || StopsOf(drop.Run) is not { } stops) return RefuseReplaced();
        return ChangeModelAsync($"Inserting {type.Display}…",
            () => _insertEvent.RaiseAsync(new InsertRequest(model!, stops, drop.At, type.TypeId, graph.Discipline)));
    }

    /// <summary>Whether a drawn component can be moved, swapped or removed; see <see cref="DropResolver.IsInline"/>.</summary>
    public bool CanEditComponent(string nodeId) =>
        IsInsertOpen && _sourceGraph is not null && DropResolver.IsInline(_sourceGraph, nodeId);

    public Task MoveComponentAsync(Document? model, string nodeId, DropCandidate drop) =>
        IsDrawn(model) && StopsOf(drop.Run) is { } stops
            ? EditComponentAsync(model, nodeId, "Moving", new ComponentEdit.Move(stops, drop.At))
            : RefuseReplaced();

    public Task SwapComponentAsync(Document? model, string nodeId, InsertableType type) =>
        EditComponentAsync(model, nodeId, "Swapping", new ComponentEdit.Swap(type.TypeId));

    public Task RemoveComponentAsync(Document? model, string nodeId) =>
        EditComponentAsync(model, nodeId, "Removing", new ComponentEdit.Remove());

    /// <summary>What to call a drawn component in a menu.</summary>
    public string ComponentName(string nodeId)
    {
        var node = _sourceGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId);
        return node?.Metadata.GetValueOrDefault("Family") as string ?? node?.Name ?? "component";
    }

    private Task EditComponentAsync(Document? model, string nodeId, string doing, ComponentEdit edit)
    {
        if (!IsDrawn(model) || _sourceGraph is not { } graph
            || graph.Nodes.FirstOrDefault(n => n.Id == nodeId) is not { } node)
            return RefuseReplaced();
        return ChangeModelAsync($"{doing} {ComponentName(nodeId)}…",
            () => _editEvent.RaiseAsync(new EditRequest(model!, node.ElementId, edit, graph.Discipline)));
    }

    /// <summary>Runs one edit at a time and reports what came of it. The redraw follows from Revit's own
    /// change event, as for any other edit.</summary>
    private async Task ChangeModelAsync(string doing, Func<Task<InsertResult>> edit)
    {
        if (_insertInFlight) return;
        _insertInFlight = true;
        StatusMessage = doing;
        try
        {
            var result = await edit();
            DebugLog.Write("Insert", $"{doing} done={result.Inserted}, stale={result.IsStale}, {result.Message}");
            if (result.IsStale)
                await ExtractAndDisplaySelectedAsync();
            else if (result.Inserted)
                _statusAfterRefresh = result.Message;
            StatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            DebugLog.Write("Insert", $"{doing} ERROR: {ex}");
            StatusMessage = $"Edit error: {ex.Message}";
        }
        finally
        {
            _insertInFlight = false;
        }
    }

    private List<RunStop>? StopsOf(ConductorRun run)
    {
        if (_sourceGraph is null) return null;
        var nodes = _sourceGraph.Nodes.ToDictionary(n => n.Id);
        if (run.NodeIds.Any(id => !nodes.ContainsKey(id))) return null;

        return run.NodeIds
            .Select(id => new RunStop(
                nodes[id].ElementId,
                nodes[id].Metadata.GetValueOrDefault("TapConnectorId") as int?))
            .ToList();
    }

    /// <summary>Shows what is known about a component, or nothing when the pointer is on none.</summary>
    public Task RequestInspectDataAsync(string? nodeId)
    {
        if (!IsInspectMode || nodeId == _inspectKey) return Task.CompletedTask;

        ResetInspect();
        if (nodeId is null || _currentGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId) is not { } node)
            return Task.CompletedTask;

        return InspectAsync(nodeId, async () =>
        {
            var data = await ReadNodeAsync(node);
            return () => CurrentInspectData = data;
        });
    }

    /// <summary>
    /// Shows the flow in the line under the pointer. The runs behind it are read once, so moving along
    /// the line answers at once.
    /// </summary>
    /// <param name="hits">Every line drawn at that spot, nearest first.</param>
    public Task RequestEdgeInspectDataAsync(IReadOnlyList<EdgeHit> hits)
    {
        if (!IsInspectMode || _sourceGraph is not { } source || _currentGraph is null) return Task.CompletedTask;

        if (source.Discipline == Discipline.Electrical)
            return InspectCircuitsAsync(source, hits);

        var (edge, fraction) = (hits[0].Edge, hits[0].Fraction);
        _inspectedSpots = ResolveDropOnEdge(edge.Source, edge.Target, fraction);

        var key = $"{edge.Source}→{edge.Target}";
        if (key == _inspectKey)
        {
            ShowInspectedRuns();
            return Task.CompletedTask;
        }

        ResetInspect();
        var runs = _inspectedSpots.Select(s => StopsOf(s.Run)).OfType<List<RunStop>>().ToList();
        if (runs.Count == 0)
        {
            _inspectKey = key;
            CurrentInspectData = new InspectData { Title = "No modeled pipe or duct behind this line" };
            return Task.CompletedTask;
        }

        return InspectAsync(key, async () =>
        {
            var readings = await _inspectRunsEvent.RaiseAsync((runs, source.Discipline));
            return () =>
            {
                _inspectedRuns = readings;
                if (readings is null)
                    CurrentInspectData = new InspectData { Title = "This line could not be matched to the model" };
                else
                    ShowInspectedRuns();
            };
        });
    }

    private Task InspectCircuitsAsync(SystemGraph source, IReadOnlyList<EdgeHit> hits)
    {
        var elements = source.Nodes.ToDictionary(n => n.Id, n => n.ElementId);
        var lines = hits
            .Select(h => h.Edge.UserData)
            .OfType<SysEdge>()
            .SelectMany(e => CircuitLines.Behind(source, e))
            .Where(e => elements.ContainsKey(e.SourceId) && elements.ContainsKey(e.TargetId))
            .Select(e => new CircuitLine(
                e.Metadata.GetValueOrDefault(OneLineView.CircuitIdKey) as long?, elements[e.SourceId], elements[e.TargetId]))
            .Distinct()
            .ToList();

        // The nearest of several lines changes as the pointer moves, but the set does not.
        var key = string.Join("|", lines.Select(l => $"{l.CircuitId}:{l.PanelId}→{l.LoadId}").OrderBy(k => k, StringComparer.Ordinal));
        if (key == _inspectKey) return Task.CompletedTask;

        ResetInspect();
        return InspectAsync(key, async () =>
        {
            var data = await _inspectCircuitsEvent.RaiseAsync(lines);
            return () => CurrentInspectData = data;
        });
    }

    private void ShowInspectedRuns()
    {
        if (_inspectedRuns is not { } runs || runs.Count != _inspectedSpots.Count) return;
        CurrentInspectData = RunInspection.Describe(runs.Select((run, i) => (run, _inspectedSpots[i].At)).ToList());
    }

    private void ResetInspect()
    {
        _inspectKey = null;
        _pendingInspect = null;
        _inspectedRuns = null;
        CurrentInspectData = null;
    }

    /// <summary>
    /// Reads from the model, one request at a time because each event holds only one. While one runs only
    /// the latest target is kept, and an answer for a target the pointer has left is dropped.
    /// </summary>
    private async Task InspectAsync(string key, Func<Task<Action?>> read)
    {
        _inspectKey = key;
        _pendingInspect = read;
        if (_isLoadingInspect) return;

        _isLoadingInspect = true;
        try
        {
            while (_pendingInspect is { } next)
            {
                _pendingInspect = null;
                var target = _inspectKey;
                Action? show = null;
                try
                {
                    show = await next();
                }
                catch (Exception ex)
                {
                    DebugLog.Write("Inspect", $"Read failed: {ex}");
                }

                if (_inspectKey == target && _pendingInspect is null) show?.Invoke();
            }
        }
        finally
        {
            _isLoadingInspect = false;
        }
    }

    private async Task<InspectData?> ReadNodeAsync(SysNode node)
    {
        if (_currentGraph is not { } graph) return null;

        var data = await _inspectDataEvent.RaiseAsync((node.ElementId, graph.Discipline, node.Metadata));
        if (data is null || graph.CriticalPath is not { } cp || !cp.ElementIds.Contains(node.ElementId))
            return data;

        var enriched = new List<InspectProperty>(data.Properties)
        {
            new("Critical Path", "Yes"),
        };
        if (cp.ElementPressureDrops.TryGetValue(node.ElementId, out var drop))
            enriched.Add(new InspectProperty("Section Pressure Drop", NumberText.Format($"{drop:F4}", CultureInfo.CurrentCulture), "Pa (internal)"));
        if (cp.TotalPressureLoss > 0)
            enriched.Add(new InspectProperty("Total Path Loss", NumberText.Format($"{cp.TotalPressureLoss:F4}", CultureInfo.CurrentCulture), "Pa (internal)"));
        return data with { Properties = enriched };
    }

    public static void RegisterInspectProvider(IInspectDataProvider provider)
    {
        InspectProviders[provider.Discipline] = provider;
    }

    internal ElementIdMap? GetElementIdMap() => _elementIdMap;

    private async Task PollSelectionAsync()
    {
        if (_isPolling || _elementIdMap is null) return;
        _isPolling = true;
        try
        {
            if (SuppressNextModelSync)
            {
                SuppressNextModelSync = false;
                return;
            }

            (var currentSelection, SelectionColor) = await _getSelectionEvent.RaiseAsync();
            if (_elementIdMap is null) return; // closed while waiting
            // What was selected before the drawing opened is marked but does not move the view.
            var isNew = _lastRevitSelection is { } last && !currentSelection.SetEquals(last);
            _lastRevitSelection = currentSelection;
            if (currentSelection.SetEquals(_lastKnownSelection)) return;

            _lastKnownSelection = currentSelection;

            MarkedSelection = _currentGraph is null ? null : SelectionMarks.Find(_currentGraph, currentSelection);

            if (isNew) RevitSelectionChanged?.Invoke(MarkedSelection);
        }
        catch
        {
            // Polling should never crash the UI
        }
        finally
        {
            _isPolling = false;
        }
    }

    private async Task PollParametersAsync()
    {
        if (_isPollingParams || _currentGraph is null || MsaglGraph is null) return;
        _isPollingParams = true;
        try
        {
            var dsSettings = GetCurrentDisciplineSettings();
            var elemParamRequests = new Dictionary<long, HashSet<string>>();

            foreach (var node in _currentGraph.Nodes)
            {
                var shown = LabelOf(node, dsSettings);
                var paramNames = DisplayedParameters(node, shown);
                if (paramNames.Count == 0) continue;

                if (!elemParamRequests.TryGetValue(node.ElementId, out var existing))
                {
                    existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    elemParamRequests[node.ElementId] = existing;
                }
                foreach (var p in paramNames) existing.Add(p);
            }

            if (elemParamRequests.Count == 0)
            {
                DebugLog.Write("ParamPoll", "No param requests — all formats use only properties");
                return;
            }

            DebugLog.Write("ParamPoll", $"Requesting params for {elemParamRequests.Count} elements, sample params: {string.Join(", ", elemParamRequests.Values.FirstOrDefault() ?? [])}");

            var items = elemParamRequests.Select(kv => (kv.Key, kv.Value)).ToList();
            var current = await _readParamsEvent.RaiseAsync(items);

            DebugLog.Write("ParamPoll", $"Got results for {current.Count} elements");

            var misses = new Dictionary<string, int>();
            foreach (var (elemId, requested) in elemParamRequests)
            {
                if (!current.TryGetValue(elemId, out var returned)) continue;
                foreach (var name in requested)
                    if (!returned.ContainsKey(name))
                        misses[name] = misses.GetValueOrDefault(name) + 1;
            }
            var missMsg = string.Join(", ", misses.OrderBy(kv => kv.Key)
                .Select(kv => $"{kv.Key} ({kv.Value} elems)"));
            if (missMsg != _lastParamMissLog)
            {
                _lastParamMissLog = missMsg;
                DebugLog.Write("ParamPoll", missMsg.Length > 0
                    ? $"Params NOT FOUND via LookupParameter: {missMsg}"
                    : "All requested params found");
            }

            var sampleElem = current.FirstOrDefault();
            if (sampleElem.Value is not null)
                DebugLog.Write("ParamPoll", $"Sample elem {sampleElem.Key}: {string.Join(", ", sampleElem.Value.Select(kv => $"{kv.Key}={kv.Value ?? "(null)"}"))}");

            var changedLabels = new Dictionary<string, string>();
            var changedTexts = new List<string>();
            foreach (var node in _currentGraph.Nodes)
            {
                if (!current.TryGetValue(node.ElementId, out var paramValues)) continue;

                var prevValues = _paramSnapshot.GetValueOrDefault(node.ElementId);
                if (prevValues is not null && ParamDictsEqual(prevValues, paramValues)) continue;

                var shown = LabelOf(node, dsSettings);
                var updatedMeta = node.Metadata.ToDictionary(m => m.Key, m => m.Value);
                foreach (var (name, value) in paramValues)
                {
                    // Found-but-unset params store "" (present-but-empty → fallback);
                    // names LookupParameter missed stay absent → LabelResolver renders ⟨Name?⟩.
                    updatedMeta[name] = value ?? "";
                }

                var tempNode = node with { Metadata = updatedMeta };
                var resolvedLabel = LabelResolver.Resolve(tempNode, shown);
                if (dsSettings is not null && MsaglGraph is not null && RiserDiagram.Of(MsaglGraph) is not null)
                    resolvedLabel = PipeData.Label(tempNode, resolvedLabel, dsSettings);
                changedLabels[node.Id] = resolvedLabel;
                if (MsaglGraph?.FindNode(node.Id) is { } drawn
                    && SymbolPlacement.Of(drawn)?.UpdateTexts(tempNode, markMissing: true) == true)
                    changedTexts.Add(node.Id);
            }

            _paramSnapshot = current;
            if (changedTexts.Count > 0)
                SymbolTextsChanged?.Invoke(changedTexts);

            DebugLog.Write("ParamPoll", $"Changed labels: {changedLabels.Count}");
            if (changedLabels.Count > 0)
            {
                var sample = changedLabels.First();
                DebugLog.Write("ParamPoll", $"Sample label: {sample.Key} → '{sample.Value}'");
                NodeLabelsChanged?.Invoke(changedLabels);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("ParamPoll", $"ERROR: {ex.Message}");
        }
        finally
        {
            _isPollingParams = false;
        }
    }

    private static bool ParamDictsEqual(Dictionary<string, string?> a, Dictionary<string, string?> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (key, val) in a)
        {
            if (!b.TryGetValue(key, out var bVal) || val != bVal) return false;
        }
        return true;
    }

    /// <summary>
    /// Extracts and displays every checked system. The selection set is single-discipline, so one
    /// round-trip covers it: electrical selections are panel ids, everything else MEP system ids.
    /// </summary>
    /// <param name="quiet">Set for a refresh nobody asked for: no progress status, and no redraw
    /// when the model change left the schematic looking the same.</param>
    private async Task ExtractAndDisplaySelectedAsync(bool quiet = false)
    {
        if (_revitRequestInFlight)
        {
            _extractRerunRequested = true;
            DebugLog.Write("VM", "ExtractAndDisplaySelectedAsync: request in flight — latched a re-extract");
            return;
        }

        var ids = _selection.CheckedIds.OrderBy(id => id).ToList();
        DebugLog.Write("VM", $"ExtractAndDisplaySelectedAsync: {ids.Count} ids, discipline={_selection.Discipline?.ToString() ?? "(none)"}");

        if (ids.Count == 0)
        {
            ClearGraph("Check systems to display");
            return;
        }

        var isElectrical = _selection.Discipline == Discipline.Electrical;
        var label = $"{ids.Count} systems";
        var note = _showNote;
        _showNote = "";
        var isPathMissing = false;
        var closings = _closings;

        _revitRequestInFlight = true;
        if (!quiet)
        {
            IsLoading = true;
            StatusMessage = $"Extracting {label}…";
        }

        try
        {
            var extracted = isElectrical
                ? await _extractPanelsEvent.RaiseAsync(ids)
                : await _extractSystemsEvent.RaiseAsync(ids);
            var graph = extracted?.Graph;

            DebugLog.Write("VM", $"ExtractAndDisplaySelectedAsync: graph={(graph is null ? "null" : $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges")}");
            if (graph is not null && ShowCriticalPath && !isElectrical)
            {
                (var path, var isRead) = await ReadCriticalPathAsync(extracted!.Document, graph.SystemIds);
                graph = graph with { CriticalPath = path };
                isPathMissing = !isRead;
            }

            // The model can be closed during any of the reads above, and what they returned is then of no use.
            if (closings != _closings || extracted is { Document.IsValidObject: false })
            {
                AdoptDocument(null);
                ClearGraph("Document closed");
                return;
            }

            // A drawing by floor also shows levels, lengths and sizes, which the comparer leaves out.
            if (quiet && graph is not null && _sourceGraph is not null
                && !DeriveDisplayGraph(graph).IsByFloor && !DeriveDisplayGraph(_sourceGraph).IsByFloor
                && SystemGraphComparer.DrawsTheSame(_sourceGraph, graph))
            {
                AdoptDocument(extracted!.Document);
                AdoptWithoutRedraw(graph);
                AddPathNote();
                return;
            }

            AdoptDocument(extracted?.Document);
            KeepViewOnUpdate = _displayedIds.SetEquals(ids);
            try
            {
                DisplayGraph(graph, label);
                StatusMessage += note;
                if (quiet && _statusAfterRefresh is not null)
                    StatusMessage = _statusAfterRefresh;
                _statusAfterRefresh = null;
                AddPathNote();
            }
            finally
            {
                KeepViewOnUpdate = false;
            }

            _displayedIds = ids.ToHashSet();
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"ExtractAndDisplaySelectedAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            _revitRequestInFlight = false;
            IsLoading = false;
            await DrainLatchedRequestsAsync();
        }

        // A refresh that changes nothing keeps the status, and with it a note from before.
        void AddPathNote()
        {
            const string pathNote = ". The critical path could not be read";
            if (isPathMissing && !StatusMessage.EndsWith(pathNote, StringComparison.Ordinal))
                StatusMessage = StatusMessage.TrimEnd('.') + pathNote;
        }
    }

    /// <summary>Clears the drawing when its model was closed in the background, where nothing else does.</summary>
    private bool ClearIfClosed(Document document)
    {
        if (document.IsValidObject) return false;
        ShowCriticalPath = false;
        AdoptDocument(null);
        ClearGraph("Document closed");
        return true;
    }

    /// <summary>The critical path to go with a new drawing, which is worth showing without it too.</summary>
    /// <returns>IsRead is false when reading failed; a system without a critical path is read as null.</returns>
    private async Task<(CriticalPathInfo? Path, bool IsRead)> ReadCriticalPathAsync(Document document, IReadOnlyList<long> systemIds)
    {
        try
        {
            return (await _criticalPathEvent.RaiseAsync((document, systemIds)), true);
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"Critical path could not be read: {ex}");
            return (null, false);
        }
    }

    /// <summary>Remembers which model is drawn. The Edit list belongs to one model, so it closes with it.</summary>
    private void AdoptDocument(Document? document)
    {
        if (!IsDrawn(document)) IsInsertOpen = false;
        _sourceDocument = document;
    }

    /// <summary>Whether the drawing shows this model. Comparing with a closed document fails in Revit.</summary>
    private bool IsDrawn(Document? document) =>
        document is { IsValidObject: true } && _sourceDocument is { IsValidObject: true } drawn && document.Equals(drawn);

    /// <summary>Keeps the drawing but takes the new graph's data, such as moved tap positions.</summary>
    private void AdoptWithoutRedraw(SystemGraph graph)
    {
        Adopt(SystemGraphComparer.KeepStart(_sourceGraph!, graph));
        _currentGraph = DeriveDisplayGraph(_sourceGraph!).Display;
        _elementIdMap = ElementIdMap.Build(_currentGraph);
    }

    /// <summary>Shared display tail: adopt the graph, rebuild the id map and MSAGL graph, and
    /// restart parameter polling. A null/empty graph clears the view.</summary>
    private void DisplayGraph(SystemGraph? graph, string label)
    {
        if (graph is null || graph.Nodes.Count == 0)
        {
            ClearGraph($"{label}: extraction returned no data");
            return;
        }

        Adopt(graph);
        RefreshDisplayGraph(label);
    }

    /// <summary>Takes an extracted graph the way the current settings draw it. A line must resolve to the same
    /// run in it as on the drawing, and a root or a visible fitting ends a run.</summary>
    private void Adopt(SystemGraph extracted)
    {
        _extractedRoot = extracted.RootNodeId;
        _sourceGraph = LayoutSelector.Prepare(
            extracted, _userSettings?.GetDiscipline(extracted.Discipline) ?? new DisciplineSettings(), _settingsStore?.Symbols);
    }

    /// <summary>What the current settings show of an extracted graph: the one-line reduction for
    /// electrical, then compaction. Every place that replaces the drawn graph must use this, or the
    /// element id map stops matching the drawing.</summary>
    private (SystemGraph Reduced, SystemGraph Display, bool IsByFloor) DeriveDisplayGraph(SystemGraph source)
    {
        var ds = _userSettings?.GetDiscipline(source.Discipline) ?? new DisciplineSettings();
        var reduced = OneLineView.Apply(source, ds);
        return (reduced, LayoutSelector.Fold(reduced, ds, _settingsStore?.Symbols), LayoutSelector.IsByFloor(LayoutSelector.Resolve(reduced, ds)));
    }

    /// <summary>Derives the display graph from <see cref="_sourceGraph"/> (compacting it when the
    /// discipline asks for it), rebuilds the id map — which then also indexes the folded chain
    /// elements — and re-renders. Called on every settings change, not just on extraction.</summary>
    private void RefreshDisplayGraph(string label)
    {
        if (_sourceGraph is null || _sourceGraph.Nodes.Count == 0)
        {
            ClearGraph($"{label}: extraction returned no data");
            return;
        }

        var ds = _userSettings?.GetDiscipline(_sourceGraph.Discipline);
        // The settings may ask for another drawing than when the graph was read.
        Adopt(_sourceGraph with { RootNodeId = _extractedRoot });
        (var reduced, _currentGraph, _) = DeriveDisplayGraph(_sourceGraph);
        FilterInsertableTypes(); // another discipline takes other components
        if (IsSettingsOpen && _settingsDiscipline != _currentGraph.Discipline) PopulateDisciplineSettings();

        _elementIdMap = ElementIdMap.Build(_currentGraph);
        ResetInspect();
        _lastKnownSelection = [];
        MarkedSelection = null;
        var drawing = MsaglGraphAdapter.ToDrawingGraph(_currentGraph, ds);
        SymbolComposer.Attach(drawing, _currentGraph, ds, _settingsStore?.Symbols);
        MsaglGraph = drawing;
        DebugLog.Write("VM", $"DisplayGraph: MSAGL graph created — {MsaglGraph.NodeCount} nodes, {MsaglGraph.EdgeCount} edges");
        LogEffectiveFormats(_currentGraph);
        BuildParamSnapshot(_currentGraph);
        MsaglGraphUpdated?.Invoke(MsaglGraph);
        _ = PollParametersAsync();

        var status = $"{label}: {_currentGraph.Nodes.Count} nodes, {_currentGraph.Edges.Count} edges";
        if (!ReferenceEquals(reduced, _sourceGraph))
            status += $" (one-line; {_sourceGraph.Nodes.Count} in total)";
        else if (!ReferenceEquals(_currentGraph, _sourceGraph))
            status += $" (compact; {_sourceGraph.Nodes.Count} elements)";
        StatusMessage = status;
    }

    private void ClearGraph(string status)
    {
        _sourceGraph = null;
        _currentGraph = null;
        _lastRevitSelection = null;
        _elementIdMap = null;
        ResetInspect();
        _displayedIds = [];
        _lastKnownSelection = [];
        MarkedSelection = null;
        MsaglGraph = null;
        MsaglGraphUpdated?.Invoke(null);
        StatusMessage = status;
    }

    /// <summary>The graph that is drawn, after folding.</summary>
    public SystemGraph? DisplayedGraph => _currentGraph;

    public string? GetNodeTooltip(string nodeId)
    {
        var node = _currentGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null) return null;

        var sb = new StringBuilder();
        sb.AppendLine(node.Name ?? node.Id);
        sb.Append(node.Kind);
        if (node.Category is not null)
            sb.Append($" — {node.Category}");

        foreach (var (key, value) in node.Metadata
                     .Where(m => !SymbolResolver.IsInternal(m.Key) && !PipeData.IsInternal(m.Key)))
        {
            if (value is not null && key is not ("TapT" or "TapConnectorId"))
                sb.Append($"\n{key}: {NumberText.Of(value)}");
        }

        return sb.ToString();
    }

    public string? GetEdgeTooltip(string sourceId, string targetId)
    {
        if (_currentGraph is null) return null;
        var edge = GraphCompactor.FindEdgeUndirected(_currentGraph, sourceId, targetId);
        if (edge is null) return null;

        var sb = new StringBuilder();

        if (edge.Metadata.TryGetValue("CircuitNumber", out var cn) && cn is not null)
        {
            sb.Append($"Circuit {cn}");
            if (edge.Metadata.TryGetValue("Voltage", out var v) && v is not null)
                sb.Append($"\nVoltage: {NumberText.Of(v)}");
            if (edge.Metadata.TryGetValue("Current", out var c) && c is not null)
                sb.Append($"\nCurrent: {c}");
            if (edge.Metadata.TryGetValue("WireSize", out var ws) && ws is not null)
                sb.Append($"\nWire Size: {ws}");
            if (edge.Metadata.TryGetValue("Rating", out var rating) && rating is not null)
                sb.Append($"\nRating: {rating}");
            if (edge.Metadata.TryGetValue("Frame", out var frame) && frame is not null)
                sb.Append($"\nFrame: {frame}");
            if (edge.Metadata.TryGetValue("Poles", out var poles) && poles is not null)
                sb.Append($"\nPoles: {poles}");
        }
        else if (edge.Metadata.TryGetValue("Compact", out var isCompact) && isCompact is true)
        {
            sb.Append($"Run: {edge.InlineComponents.Count} elements");
            if (edge.Metadata.TryGetValue("ParallelRuns", out var runs) && runs is not null)
                sb.Append($" ({runs} parallel runs)");
        }
        else
        {
            sb.Append($"{edge.Kind} connection");
        }

        if (edge.InlineComponents.Count > 0)
        {
            const int maxListed = 12;
            sb.Append($"\nInline: {edge.InlineComponents.Count}");
            for (var i = 0; i < edge.InlineComponents.Count; i++)
            {
                if (i == maxListed)
                {
                    sb.Append("\n  …");
                    break;
                }

                var ic = edge.InlineComponents[i];
                sb.Append(CultureInfo.CurrentCulture, $"\n  {ic.Name ?? ic.Id} (t={ic.T:F2})");
            }
        }

        return sb.ToString();
    }

    public async Task OnGraphEdgeClicked(string sourceId, string targetId)
    {
        if (_currentGraph is null) return;

        var edge = GraphCompactor.FindEdgeUndirected(_currentGraph, sourceId, targetId);

        if (edge?.Metadata.TryGetValue("CircuitId", out var cidObj) == true && cidObj is long circuitId)
        {
            SuppressNextModelSync = true;
            await _setSelectionEvent.RaiseAsync([circuitId]);
            return;
        }

        // A compact edge stands for the whole folded run: clicking it selects every element in it.
        if (edge is not null && edge.InlineComponents.Count > 0)
        {
            await OnGraphSelectionChanged(edge.InlineComponents.Select(ic => ic.Id).ToArray());
            return;
        }

        await OnGraphSelectionChanged([sourceId, targetId]);
    }

    public void OnDocumentAvailable()
    {
        DebugLog.Write("VM", "OnDocumentAvailable: triggering LoadSystemsAsync");
        _ = LoadSystemsAsync();
    }

    public void OnDocumentClosing()
    {
        DebugLog.Write("VM", "OnDocumentClosing: clearing all state");
        IsSettingsOpen = false;
        CategorySettings.Clear();
        _closings++;
        AdoptDocument(null);
        _modelChangeTimer?.Stop();
        _modelChangePending = false;
        _systemListStale = false;
        _displayedIds = [];
        _sourceGraph = null;
        _currentGraph = null;
        _lastRevitSelection = null;
        _elementIdMap = null;
        _lastKnownSelection = [];
        _paramSnapshot = new();
        IsInspectMode = false;
        ResetInspect();
        ShowCriticalPath = false;
        MsaglGraph = null;
        MsaglGraphUpdated?.Invoke(null);
        MarkedSelection = null;
        _selectionDebounceTimer?.Stop();
        _extractRerunRequested = false;
        _loadRerunRequested = false;
        _systemsToShow = null;
        _allSystems = [];
        _selection.Clear();
        _selection.ReplaceSystems([]);
        AvailableSystemTypes = [];
        SelectedSystemType = null;
        RebuildSelectionItems();
        StatusMessage = "Document closed";
    }

    private void LogEffectiveFormats(SystemGraph graph)
    {
        var ds = _userSettings?.GetDiscipline(graph.Discipline);
        var lines = graph.Nodes
            .Where(n => n.Category is not null)
            .GroupBy(n => (n.Kind, n.Category))
            .Select(g =>
            {
                var cfg = EffectiveConfigResolver.Resolve(g.Key.Kind, g.Key.Category, ds);
                return $"{g.Key.Category}/{g.Key.Kind}: \"{cfg.Label.Format}\"";
            });
        DebugLog.Write("Labels", $"Effective formats — {string.Join(" | ", lines)}");
    }

    private void BuildParamSnapshot(SystemGraph graph)
    {
        _paramSnapshot = new Dictionary<long, Dictionary<string, string?>>();
        var dsSettings = GetCurrentDisciplineSettings();
        foreach (var node in graph.Nodes)
        {
            var shown = LabelOf(node, dsSettings);
            var paramNames = DisplayedParameters(node, shown);
            if (paramNames.Count == 0) continue;

            var values = new Dictionary<string, string?>();
            foreach (var name in paramNames)
                values[name] = NumberText.Of(node.Metadata.GetValueOrDefault(name));
            _paramSnapshot[node.ElementId] = values;
        }
    }
}
