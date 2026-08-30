using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Msagl.Drawing;
using Nice3point.Revit.Toolkit.External;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Revit.Sync;

namespace SbPlus.Revit.UI;

public sealed partial class SystemBrowserViewModel : ObservableObject
{
    private readonly AsyncRequestExternalEvent<List<SystemInfo>> _enumerateEvent =
        new(app => RevitSystemService.EnumerateSystems(app.ActiveUIDocument.Document));

    private readonly AsyncRequestExternalEvent<long, SystemGraph?> _extractEvent =
        new((app, systemId) => RevitSystemService.ExtractSystem(app.ActiveUIDocument.Document, systemId));

    [ObservableProperty] private ObservableCollection<SystemInfo> _filteredSystems = [];
    [ObservableProperty] private SystemInfo? _selectedSystem;
    [ObservableProperty] private List<Discipline> _availableDisciplines = [];
    [ObservableProperty] private Discipline? _selectedDiscipline;
    [ObservableProperty] private Graph? _msaglGraph;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _statusMessage = "Select Refresh to load systems";

    private List<SystemInfo> _allSystems = [];

    [RelayCommand]
    private async Task LoadSystemsAsync()
    {
        IsLoading = true;
        StatusMessage = "Loading systems…";
        try
        {
            _allSystems = await _enumerateEvent.RaiseAsync();

            AvailableDisciplines = _allSystems
                .Select(s => s.Discipline)
                .Distinct()
                .OrderBy(d => d)
                .ToList();

            ApplyDisciplineFilter();
            StatusMessage = $"{_allSystems.Count} systems loaded";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (SelectedSystem is not null)
            await ExtractAndDisplayAsync(SelectedSystem);
        else
            await LoadSystemsAsync();
    }

    partial void OnSelectedDisciplineChanged(Discipline? value)
    {
        ApplyDisciplineFilter();
    }

    partial void OnSelectedSystemChanged(SystemInfo? value)
    {
        if (value is not null)
            _ = ExtractAndDisplayAsync(value);
    }

    private async Task ExtractAndDisplayAsync(SystemInfo systemInfo)
    {
        IsLoading = true;
        StatusMessage = $"Extracting {systemInfo.Name}…";
        try
        {
            var graph = await _extractEvent.RaiseAsync(systemInfo.SystemId);

            if (graph is not null)
            {
                MsaglGraph = MsaglGraphAdapter.ToDrawingGraph(graph);
                StatusMessage = $"{graph.Nodes.Count} nodes, {graph.Edges.Count} edges";
            }
            else
            {
                StatusMessage = "Extraction returned no data";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyDisciplineFilter()
    {
        var filtered = SelectedDiscipline is { } d
            ? _allSystems.Where(s => s.Discipline == d)
            : _allSystems;

        FilteredSystems = new ObservableCollection<SystemInfo>(filtered);
    }
}
