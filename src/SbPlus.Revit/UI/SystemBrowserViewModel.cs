using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Msagl.Drawing;
using Nice3point.Revit.Toolkit.External;
using SbPlus.Core.Inspection;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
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
        _userSettings = _settingsStore.Current;
        if (IsSettingsOpen)
            PopulateCategorySettings();
        if (_currentGraph is not null)
        {
            _paramSnapshot.Clear();
            MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(_currentGraph, GetCurrentDisciplineSettings());
            LogEffectiveFormats(_currentGraph);
            MsaglGraphUpdated?.Invoke(MsaglGraph);
            StatusMessage = $"Settings updated — {_currentGraph.SystemTypeName}";
            _ = PollParametersAsync();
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

    private readonly AsyncRequestExternalEvent<List<SystemInfo>> _enumerateEvent =
        new(app =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? [] : RevitSystemService.EnumerateSystems(doc);
        });

    private readonly AsyncRequestExternalEvent<(string TypeName, Discipline Discipline), SystemGraph?> _extractTypeEvent =
        new((app, arg) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? null : RevitSystemService.ExtractSystemType(doc, arg.TypeName, arg.Discipline);
        });

    private readonly AsyncRequestExternalEvent<(long SystemId, string TypeName), SystemGraph?> _extractSingleEvent =
        new((app, arg) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? null : RevitSystemService.ExtractSingleSystem(doc, arg.SystemId, arg.TypeName);
        });

    private readonly AsyncRequestExternalEvent<List<long>, bool> _setSelectionEvent =
        new((app, elementIds) =>
        {
            var uidoc = app.ActiveUIDocument;
            uidoc?.Selection.SetElementIds(
                elementIds.Select(id => new ElementId(id)).ToList());
            return true;
        });

    private readonly AsyncRequestExternalEvent<HashSet<long>> _getSelectionEvent =
        new(app =>
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc is null) return [];
            return uidoc.Selection.GetElementIds().Select(id => id.Value).ToHashSet();
        });

    private readonly AsyncRequestExternalEvent<long, SystemGraph?> _extractPanelEvent =
        new((app, panelId) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? null : RevitSystemService.ExtractElectricalPanel(doc, panelId);
        });

    private readonly AsyncRequestExternalEvent<string, SystemGraph?> _extractAllPanelsEvent =
        new((app, typeName) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? null : RevitSystemService.ExtractAllElectricalPanels(doc, typeName);
        });

    private readonly AsyncRequestExternalEvent<string, List<SystemInfo>> _enumeratePanelsEvent =
        new((app, typeName) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? [] : RevitSystemService.EnumerateElectricalPanels(doc, typeName);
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

    private readonly AsyncRequestExternalEvent<string, string?> _captureToSheetEvent =
        new((app, pngPath) =>
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc is null) return "No active document";
            var doc = uidoc.Document;
            var view = doc.ActiveView;

            if (view is not ViewSheet sheet)
                return "Active view is not a sheet. Navigate to a sheet view first.";

            using var tx = new Transaction(doc, "SB+ Capture to Sheet");
            tx.Start();

            var options = new ImageTypeOptions(pngPath, false, ImageTypeSource.Import);
            var imgType = ImageType.Create(doc, options);

            var placement = new ImagePlacementOptions(
                new XYZ(1.0, 1.0, 0.0),
                BoxPlacement.Center);
            ImageInstance.Create(doc, sheet, imgType.Id, placement);

            tx.Commit();
            return null;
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

    private readonly AsyncRequestExternalEvent<IReadOnlyList<long>, CriticalPathInfo?> _criticalPathEvent =
        new((app, systemIds) =>
        {
            var doc = app.ActiveUIDocument?.Document;
            return doc is null ? null : RevitSystemService.ExtractCriticalPath(doc, systemIds);
        });

    [ObservableProperty] private ObservableCollection<SystemInfo> _filteredSystems = [];
    [ObservableProperty] private SystemInfo? _selectedSystem;
    [ObservableProperty] private List<string> _availableSystemTypes = [];
    [ObservableProperty] private string? _selectedSystemType;
    [ObservableProperty] private Graph? _msaglGraph;
    [ObservableProperty] private bool _isLoading;

    public event Action<Graph?>? MsaglGraphUpdated;
    [ObservableProperty] private string _statusMessage = "Select Refresh to load systems";
    [ObservableProperty] private HashSet<string>? _highlightedNodeIds;
    [ObservableProperty] private bool _isInspectMode;
    [ObservableProperty] private InspectData? _currentInspectData;
    [ObservableProperty] private bool _showCriticalPath;
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private ColorSchemeMode _selectedColorScheme = ColorSchemeMode.InheritFromRevit;
    [ObservableProperty] private LayoutDirection _selectedLayoutDirection = LayoutDirection.SugiyamaLeftToRight;
    [ObservableProperty] private ObservableCollection<CategorySettingsItemViewModel> _categorySettings = [];

    public IReadOnlyList<ColorSchemeMode> ColorSchemeModes { get; } = Enum.GetValues<ColorSchemeMode>().ToList();
    public IReadOnlyList<LayoutDirection> LayoutDirections { get; } = Enum.GetValues<LayoutDirection>().ToList();

    private static readonly SystemInfo AllSystemsSentinel = new(long.MinValue, "<All>", "", Discipline.Duct);

    private List<SystemInfo> _allSystems = [];
    private ElementIdMap? _elementIdMap;
    private SystemGraph? _currentGraph;
    private UserSettings? _userSettings;
    internal volatile bool SuppressNextModelSync;
    private HashSet<long> _lastKnownSelection = [];
    private bool _isPolling;
    private DispatcherTimer? _selectionPollTimer;
    private Dictionary<long, Dictionary<string, string?>> _paramSnapshot = new();
    private bool _isPollingParams;
    private string _lastParamMissLog = "";
    private DispatcherTimer? _paramPollTimer;
    private string? _lastInspectNodeId;
    private bool _isLoadingInspect;

    public event Action<Dictionary<string, string>>? NodeLabelsChanged;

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
        DebugLog.Write("VM", $"LoadSystemsAsync: IsLoading={IsLoading}, thread={Environment.CurrentManagedThreadId}");
        if (IsLoading) return;
        IsLoading = true;
        StatusMessage = "Loading systems…";
        try
        {
            DebugLog.Write("VM", "LoadSystemsAsync: calling _enumerateEvent.RaiseAsync()");
            _allSystems = await _enumerateEvent.RaiseAsync();
            DebugLog.Write("VM", $"LoadSystemsAsync: got {_allSystems.Count} systems, thread={Environment.CurrentManagedThreadId}");

            AvailableSystemTypes = _allSystems
                .Select(s => s.SystemTypeName)
                .Distinct()
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();

            DebugLog.Write("VM", $"LoadSystemsAsync: {AvailableSystemTypes.Count} types: [{string.Join(", ", AvailableSystemTypes)}]");
            ApplySystemTypeFilter();

            if (AvailableSystemTypes.Count > 0 && SelectedSystemType is null)
            {
                DebugLog.Write("VM", $"LoadSystemsAsync: auto-selecting first type: {AvailableSystemTypes[0]}");
                SelectedSystemType = AvailableSystemTypes[0];
            }

            StatusMessage = $"{_allSystems.Count} systems loaded ({AvailableSystemTypes.Count} types)";
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"LoadSystemsAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            DebugLog.Write("VM", "LoadSystemsAsync: done");
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        DebugLog.Write("VM", $"RefreshAsync: SelectedSystem={SelectedSystem?.Name ?? "(null)"}, SelectedSystemType={SelectedSystemType ?? "(null)"}");
        if (SelectedSystem is not null && !ReferenceEquals(SelectedSystem, AllSystemsSentinel))
        {
            if (SelectedSystem.Discipline == Discipline.Electrical)
                await ExtractAndDisplayPanelAsync(SelectedSystem);
            else
                await ExtractAndDisplaySingleAsync(SelectedSystem);
        }
        else if (SelectedSystemType is not null)
            await ExtractAndDisplayAsync(SelectedSystemType);
        else
            await LoadSystemsAsync();
    }

    partial void OnSelectedSystemTypeChanged(string? value)
    {
        DebugLog.Write("VM", $"OnSelectedSystemTypeChanged: {value ?? "(null)"}, thread={Environment.CurrentManagedThreadId}");
        var isElectrical = value is not null
            && _allSystems.Any(s => s.SystemTypeName == value && s.Discipline == Discipline.Electrical);
        if (!isElectrical)
            ApplySystemTypeFilter();
        if (value is not null)
            _ = ExtractAndDisplayAsync(value);
    }

    partial void OnSelectedSystemChanged(SystemInfo? value)
    {
        DebugLog.Write("VM", $"OnSelectedSystemChanged: {value?.Name ?? "(null)"}, type={value?.SystemTypeName ?? "(null)"}");
        if (value is null || IsLoading) return;
        if (ReferenceEquals(value, AllSystemsSentinel))
        {
            if (SelectedSystemType is not null)
                _ = ExtractAndDisplayAsync(SelectedSystemType);
        }
        else if (SelectedSystemType != value.SystemTypeName)
            SelectedSystemType = value.SystemTypeName;
        else if (value.Discipline == Discipline.Electrical)
            _ = ExtractAndDisplayPanelAsync(value);
        else
            _ = ExtractAndDisplaySingleAsync(value);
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
            CurrentInspectData = null;
            _lastInspectNodeId = null;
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
            if (dlg.FileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                SaveAsSvg(dlg.FileName);
            else
                SaveAsPng(dlg.FileName);

            StatusMessage = $"Saved to {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Save failed: {ex.Message}";
        }
    }

    private void SaveAsSvg(string path)
    {
        using var ms = new MemoryStream();
        var writer = new Microsoft.Msagl.Drawing.SvgGraphWriter(ms, MsaglGraph!);
        writer.Write();
        var svg = Encoding.UTF8.GetString(ms.ToArray());

        var labels = new StringBuilder();
        foreach (var node in MsaglGraph!.Nodes)
        {
            var labelText = node.LabelText?.Trim();
            if (string.IsNullOrEmpty(labelText) || labelText == " ") continue;
            if (node.GeometryNode is null) continue;

            var cx = node.GeometryNode.BoundingBox.Center.X;
            var cy = -node.GeometryNode.BoundingBox.Center.Y;
            var lines = labelText.Split('\n');

            if (lines.Length == 1)
            {
                labels.Append($"    <text x=\"{cx:F2}\" y=\"{cy:F2}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"12\" fill=\"#000000\">{XmlEscape(lines[0])}</text>\n");
            }
            else
            {
                var lineH = 14.0;
                var startDy = -(lines.Length - 1) * lineH / 2.0;
                labels.Append($"    <text x=\"{cx:F2}\" y=\"{cy:F2}\" text-anchor=\"middle\" dominant-baseline=\"central\" font-family=\"Arial,sans-serif\" font-size=\"12\" fill=\"#000000\">");
                for (int i = 0; i < lines.Length; i++)
                {
                    var dy = i == 0 ? startDy : lineH;
                    labels.Append($"<tspan x=\"{cx:F2}\" dy=\"{dy:F2}\">{XmlEscape(lines[i])}</tspan>");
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

    [RelayCommand]
    private async Task CaptureToSheetAsync()
    {
        if (MsaglGraph is null) return;

        var bytes = CaptureGraphFunc?.Invoke(4);
        if (bytes is null)
        {
            StatusMessage = "No graph to capture.";
            return;
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"SbPlus_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(tempPath, bytes);

        StatusMessage = "Inserting on sheet…";
        try
        {
            var error = await _captureToSheetEvent.RaiseAsync(tempPath);
            StatusMessage = error ?? $"Image placed on sheet";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Sheet capture failed: {ex.Message}";
        }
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

        var updated = _userSettings with { ColorScheme = SelectedColorScheme };

        if (_currentGraph is not null)
        {
            var discipline = _currentGraph.Discipline;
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

            var newDs = ds with { CategoryOverrides = overrides, Layout = SelectedLayoutDirection };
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

    private void PopulateCategorySettings()
    {
        CategorySettings.Clear();
        if (_currentGraph is null || _userSettings is null) return;

        var discipline = _currentGraph.Discipline;
        var ds = _userSettings.GetDiscipline(discipline);
        SelectedLayoutDirection = ds.Layout;
        SelectedColorScheme = _userSettings.ColorScheme;

        var categories = _currentGraph.Nodes
            .Where(n => n.Category is not null)
            .Select(n => n.Category!)
            .Distinct()
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var cat in categories)
        {
            ds.CategoryOverrides.TryGetValue(cat, out var existing);
            var nodeKind = _currentGraph.Nodes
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
            var items = new List<(string Category, long ElementId)>();
            foreach (var cs in CategorySettings)
            {
                var node = _currentGraph.Nodes.FirstOrDefault(n => n.Category == cs.CategoryName);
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
        if (_currentGraph is null || _currentGraph.Discipline is not (Discipline.Duct or Discipline.Piping))
        {
            ShowCriticalPath = false;
            return;
        }

        ShowCriticalPath = !ShowCriticalPath;

        if (ShowCriticalPath)
        {
            StatusMessage = "Extracting critical path…";
            try
            {
                var cpInfo = await _criticalPathEvent.RaiseAsync(_currentGraph.SystemIds);
                _currentGraph = _currentGraph with { CriticalPath = cpInfo };
                MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(_currentGraph, GetCurrentDisciplineSettings());
                MsaglGraphUpdated?.Invoke(MsaglGraph);
                StatusMessage = cpInfo is not null
                    ? $"Critical path: {cpInfo.ElementIds.Count} elements"
                    : "No critical path data available";
            }
            catch (Exception ex)
            {
                DebugLog.Write("VM", $"ToggleCriticalPath ERROR: {ex}");
                StatusMessage = $"Critical path error: {ex.Message}";
                ShowCriticalPath = false;
            }
        }
        else
        {
            _currentGraph = _currentGraph with { CriticalPath = null };
            MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(_currentGraph, GetCurrentDisciplineSettings());
            MsaglGraphUpdated?.Invoke(MsaglGraph);
            StatusMessage = $"{_currentGraph.SystemTypeName}: {_currentGraph.Nodes.Count} nodes, {_currentGraph.Edges.Count} edges";
        }
    }

    public async Task RequestInspectDataAsync(string? nodeId)
    {
        if (!IsInspectMode || _isLoadingInspect) return;

        if (nodeId == _lastInspectNodeId) return;
        _lastInspectNodeId = nodeId;

        if (nodeId is null || _currentGraph is null)
        {
            CurrentInspectData = null;
            return;
        }

        var node = _currentGraph.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
        {
            CurrentInspectData = null;
            return;
        }

        _isLoadingInspect = true;
        try
        {
            var data = await _inspectDataEvent.RaiseAsync((node.ElementId, _currentGraph.Discipline, node.Metadata));
            if (data is not null && _currentGraph.CriticalPath is { } cp && cp.ElementIds.Contains(node.ElementId))
            {
                var enriched = new List<InspectProperty>(data.Properties)
                {
                    new("Critical Path", "Yes"),
                };
                if (cp.ElementPressureDrops.TryGetValue(node.ElementId, out var drop))
                    enriched.Add(new InspectProperty("Section Pressure Drop", drop.ToString("F4"), "Pa (internal)"));
                if (cp.TotalPressureLoss > 0)
                    enriched.Add(new InspectProperty("Total Path Loss", cp.TotalPressureLoss.ToString("F4"), "Pa (internal)"));
                data = data with { Properties = enriched };
            }
            CurrentInspectData = data;
        }
        catch
        {
            CurrentInspectData = null;
        }
        finally
        {
            _isLoadingInspect = false;
        }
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

            var currentSelection = await _getSelectionEvent.RaiseAsync();
            if (currentSelection.SetEquals(_lastKnownSelection)) return;

            _lastKnownSelection = currentSelection;

            if (currentSelection.Count == 0)
            {
                HighlightedNodeIds = null;
                return;
            }

            var graphIds = _elementIdMap.GetGraphIds(currentSelection).ToHashSet();
            HighlightedNodeIds = graphIds.Count > 0 ? graphIds : null;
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
                var config = EffectiveConfigResolver.Resolve(node.Kind, node.Category, dsSettings);
                var paramNames = LabelResolver.ExtractParameterNames(config.Label.Format);
                if (config.Label.FallbackFormat is not null)
                {
                    var fallbackNames = LabelResolver.ExtractParameterNames(config.Label.FallbackFormat);
                    paramNames = paramNames.Concat(fallbackNames).Distinct().ToList();
                }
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
            foreach (var node in _currentGraph.Nodes)
            {
                if (!current.TryGetValue(node.ElementId, out var paramValues)) continue;

                var prevValues = _paramSnapshot.GetValueOrDefault(node.ElementId);
                if (prevValues is not null && ParamDictsEqual(prevValues, paramValues)) continue;

                var config = EffectiveConfigResolver.Resolve(node.Kind, node.Category, dsSettings);
                var updatedMeta = new Dictionary<string, object?>(node.Metadata);
                foreach (var (name, value) in paramValues)
                {
                    // Found-but-unset params store "" (present-but-empty → fallback);
                    // names LookupParameter missed stay absent → LabelResolver renders ⟨Name?⟩.
                    updatedMeta[name] = value ?? "";
                }

                var tempNode = node with { Metadata = updatedMeta };
                var resolvedLabel = LabelResolver.Resolve(tempNode, config.Label);
                changedLabels[node.Id] = resolvedLabel;
            }

            _paramSnapshot = current;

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

    private async Task ExtractAndDisplayAsync(string systemTypeName)
    {
        DebugLog.Write("VM", $"ExtractAndDisplayAsync: type={systemTypeName}, thread={Environment.CurrentManagedThreadId}");
        var firstSystem = _allSystems.FirstOrDefault(s => s.SystemTypeName == systemTypeName);
        if (firstSystem is null)
        {
            DebugLog.Write("VM", $"ExtractAndDisplayAsync: no system found for type={systemTypeName}");
            return;
        }

        var isElectrical = firstSystem.Discipline == Discipline.Electrical;
        DebugLog.Write("VM", $"ExtractAndDisplayAsync: discipline={firstSystem.Discipline}, electrical={isElectrical}");
        IsLoading = true;
        StatusMessage = $"Extracting {systemTypeName}…";
        try
        {
            if (isElectrical)
            {
                var panelInfos = await _enumeratePanelsEvent.RaiseAsync(systemTypeName);
                DebugLog.Write("VM", $"ExtractAndDisplayAsync: enumerated {panelInfos.Count} panels for {systemTypeName}");
                panelInfos.Insert(0, AllSystemsSentinel);
                FilteredSystems = new ObservableCollection<SystemInfo>(panelInfos);
            }

            var graph = isElectrical
                ? await _extractAllPanelsEvent.RaiseAsync(systemTypeName)
                : await _extractTypeEvent.RaiseAsync((systemTypeName, firstSystem.Discipline));
            DebugLog.Write("VM", $"ExtractAndDisplayAsync: extract returned, graph={(graph is null ? "null" : $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges")}");

            if (graph is not null && graph.Nodes.Count > 0)
            {
                _currentGraph = graph;
                _elementIdMap = ElementIdMap.Build(graph);

                if (!isElectrical)
                {
                    var matching = _allSystems.Where(s => graph.SystemIds.Contains(s.SystemId)).ToList();
                    matching.Insert(0, AllSystemsSentinel);
                    FilteredSystems = new ObservableCollection<SystemInfo>(matching);
                }

                SelectedSystem = AllSystemsSentinel;
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(graph, _userSettings?.GetDiscipline(graph.Discipline));
                DebugLog.Write("VM", $"ExtractAndDisplayAsync: MSAGL graph created — {MsaglGraph.NodeCount} nodes, {MsaglGraph.EdgeCount} edges");
                LogEffectiveFormats(graph);
                BuildParamSnapshot(graph);
                MsaglGraphUpdated?.Invoke(MsaglGraph);
                _ = PollParametersAsync();
                StatusMessage = isElectrical
                    ? $"{systemTypeName}: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges ({FilteredSystems.Count - 1} panels)"
                    : $"{systemTypeName}: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges ({graph.SystemIds.Count} systems)";
            }
            else
            {
                DebugLog.Write("VM", "ExtractAndDisplayAsync: null/empty graph — clearing");
                _currentGraph = null;
                _elementIdMap = null;
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = null;
                MsaglGraphUpdated?.Invoke(null);
                StatusMessage = $"{systemTypeName}: extraction returned no data";
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"ExtractAndDisplayAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            DebugLog.Write("VM", "ExtractAndDisplayAsync: done");
        }
    }

    private async Task ExtractAndDisplaySingleAsync(SystemInfo system)
    {
        DebugLog.Write("VM", $"ExtractAndDisplaySingleAsync: {system.Name} (Id:{system.SystemId})");
        IsLoading = true;
        StatusMessage = $"Extracting {system.Name}…";
        try
        {
            var graph = await _extractSingleEvent.RaiseAsync((system.SystemId, system.SystemTypeName));
            DebugLog.Write("VM", $"ExtractAndDisplaySingleAsync: result={(graph is null ? "null" : $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges")}");

            if (graph is not null && graph.Nodes.Count > 0)
            {
                _currentGraph = graph;
                _elementIdMap = ElementIdMap.Build(graph);
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(graph, _userSettings?.GetDiscipline(graph.Discipline));
                LogEffectiveFormats(graph);
                BuildParamSnapshot(graph);
                MsaglGraphUpdated?.Invoke(MsaglGraph);
                _ = PollParametersAsync();
                StatusMessage = $"{system.Name}: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges";
            }
            else
            {
                _currentGraph = null;
                _elementIdMap = null;
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = null;
                MsaglGraphUpdated?.Invoke(null);
                StatusMessage = $"{system.Name}: extraction returned no data";
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"ExtractAndDisplaySingleAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task ExtractAndDisplayPanelAsync(SystemInfo panel)
    {
        DebugLog.Write("VM", $"ExtractAndDisplayPanelAsync: {panel.Name} (Id:{panel.SystemId})");
        IsLoading = true;
        StatusMessage = $"Extracting panel {panel.Name}…";
        try
        {
            var graph = await _extractPanelEvent.RaiseAsync(panel.SystemId);
            DebugLog.Write("VM", $"ExtractAndDisplayPanelAsync: result={(graph is null ? "null" : $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges")}");

            if (graph is not null && graph.Nodes.Count > 0)
            {
                _currentGraph = graph;
                _elementIdMap = ElementIdMap.Build(graph);
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(graph, _userSettings?.GetDiscipline(graph.Discipline));
                LogEffectiveFormats(graph);
                BuildParamSnapshot(graph);
                MsaglGraphUpdated?.Invoke(MsaglGraph);
                _ = PollParametersAsync();
                StatusMessage = $"{panel.Name}: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges";
            }
            else
            {
                _currentGraph = null;
                _elementIdMap = null;
                _lastKnownSelection = [];
                HighlightedNodeIds = null;
                MsaglGraph = null;
                MsaglGraphUpdated?.Invoke(null);
                StatusMessage = $"{panel.Name}: no circuits found";
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"ExtractAndDisplayPanelAsync ERROR: {ex}");
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public string? GetNodeTooltip(string nodeId)
    {
        var node = _currentGraph?.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null) return null;

        var sb = new StringBuilder();
        sb.AppendLine(node.Name ?? node.Id);
        sb.Append(node.Kind);
        if (node.Category is not null)
            sb.Append($" — {node.Category}");

        foreach (var (key, value) in node.Metadata)
        {
            if (value is not null)
                sb.Append($"\n{key}: {value}");
        }

        return sb.ToString();
    }

    public string? GetEdgeTooltip(string sourceId, string targetId)
    {
        var edge = _currentGraph?.Edges.FirstOrDefault(
            e => e.SourceId == sourceId && e.TargetId == targetId);
        if (edge is null) return null;

        var sb = new StringBuilder();

        if (edge.Metadata.TryGetValue("CircuitNumber", out var cn) && cn is not null)
        {
            sb.Append($"Circuit {cn}");
            if (edge.Metadata.TryGetValue("Voltage", out var v) && v is not null)
                sb.Append($"\nVoltage: {v}");
            if (edge.Metadata.TryGetValue("Current", out var c) && c is not null)
                sb.Append($"\nCurrent: {c}");
            if (edge.Metadata.TryGetValue("WireSize", out var ws) && ws is not null)
                sb.Append($"\nWire Size: {ws}");
        }
        else
        {
            sb.Append($"{edge.Kind} connection");
        }

        if (edge.InlineComponents.Count > 0)
        {
            sb.Append($"\nInline: {edge.InlineComponents.Count}");
            foreach (var ic in edge.InlineComponents)
                sb.Append($"\n  {ic.Name ?? ic.Id} (t={ic.T:F2})");
        }

        return sb.ToString();
    }

    public Task RequestEdgeInspectDataAsync(string? sourceId, string? targetId)
    {
        if (!IsInspectMode) return Task.CompletedTask;

        var edgeKey = sourceId is not null && targetId is not null ? $"{sourceId}→{targetId}" : null;
        if (edgeKey == _lastInspectNodeId) return Task.CompletedTask;
        _lastInspectNodeId = edgeKey;

        if (sourceId is null || targetId is null || _currentGraph is null)
        {
            CurrentInspectData = null;
            return Task.CompletedTask;
        }

        var edge = _currentGraph.Edges.FirstOrDefault(
            e => e.SourceId == sourceId && e.TargetId == targetId);
        if (edge is null || edge.Metadata.Count == 0)
        {
            CurrentInspectData = null;
            return Task.CompletedTask;
        }

        var props = new List<InspectProperty>();
        if (edge.Metadata.TryGetValue("CircuitNumber", out var cn) && cn is not null)
            props.Add(new InspectProperty("Circuit", cn.ToString()!));
        if (edge.Metadata.TryGetValue("Voltage", out var v) && v is not null)
            props.Add(new InspectProperty("Voltage", v.ToString()!));
        if (edge.Metadata.TryGetValue("Current", out var c) && c is not null)
            props.Add(new InspectProperty("Apparent Current", c.ToString()!));
        if (edge.Metadata.TryGetValue("WireSize", out var ws) && ws is not null)
            props.Add(new InspectProperty("Wire Size", ws.ToString()!));

        CurrentInspectData = props.Count > 0
            ? new InspectData { Title = $"Power Circuit {cn}", Properties = props }
            : null;

        return Task.CompletedTask;
    }

    public async Task OnGraphEdgeClicked(string sourceId, string targetId)
    {
        if (_currentGraph is null) return;

        var edge = _currentGraph.Edges.FirstOrDefault(
            e => e.SourceId == sourceId && e.TargetId == targetId);

        if (edge?.Metadata.TryGetValue("CircuitId", out var cidObj) == true && cidObj is long circuitId)
        {
            SuppressNextModelSync = true;
            await _setSelectionEvent.RaiseAsync([circuitId]);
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
        _currentGraph = null;
        _elementIdMap = null;
        _lastKnownSelection = [];
        _paramSnapshot = new();
        IsInspectMode = false;
        CurrentInspectData = null;
        _lastInspectNodeId = null;
        ShowCriticalPath = false;
        MsaglGraph = null;
        MsaglGraphUpdated?.Invoke(null);
        HighlightedNodeIds = null;
        _allSystems = [];
        AvailableSystemTypes = [];
        FilteredSystems = [];
        SelectedSystemType = null;
        SelectedSystem = null;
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
            var config = EffectiveConfigResolver.Resolve(node.Kind, node.Category, dsSettings);
            var paramNames = LabelResolver.ExtractParameterNames(config.Label.Format);
            if (config.Label.FallbackFormat is not null)
                paramNames = paramNames.Concat(LabelResolver.ExtractParameterNames(config.Label.FallbackFormat)).Distinct().ToList();
            if (paramNames.Count == 0) continue;

            var values = new Dictionary<string, string?>();
            foreach (var name in paramNames)
                values[name] = node.Metadata.GetValueOrDefault(name)?.ToString();
            _paramSnapshot[node.ElementId] = values;
        }
    }

    private void ApplySystemTypeFilter()
    {
        var filtered = SelectedSystemType is { } t
            ? _allSystems.Where(s => s.SystemTypeName == t)
            : _allSystems;

        FilteredSystems = new ObservableCollection<SystemInfo>(filtered);
    }
}
