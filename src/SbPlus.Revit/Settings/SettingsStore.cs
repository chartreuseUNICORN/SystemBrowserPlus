using System.IO;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Settings;

public sealed class SettingsStore
{
    private static readonly string SettingsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SystemBrowserPlus");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public UserSettings Current { get; private set; } = new();

    /// <summary>What could not be read in the settings file.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>Built-in symbols plus those in <see cref="SymbolFolder"/>.</summary>
    public SymbolCatalog Symbols { get; private set; } = SymbolCatalog.BuiltIn;

    public string SymbolFolder => string.IsNullOrWhiteSpace(Current.SymbolFolder)
        ? Path.Combine(SettingsDir, "symbols")
        : Environment.ExpandEnvironmentVariables(Current.SymbolFolder!.Trim());

    private void LoadSymbols()
    {
        Symbols = SymbolCatalog.Load(SymbolFolder);
        DebugLog.Write("SettingsStore", $"{Symbols.CustomNames.Count} symbol file(s) in {SymbolFolder}");
        foreach (var problem in Symbols.Problems)
            DebugLog.Write("SettingsStore", $"Symbol file skipped: {problem}");
    }

    /// <summary>Reads the symbol folder again after a change to its files, and has the open schematic redrawn.</summary>
    public void ReloadSymbols()
    {
        LoadSymbols();
        try
        {
            SettingsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            // The files are saved; a drawing that fails must not look like a failed save.
            DebugLog.Write("SettingsStore", $"Redraw with new symbols failed: {ex}");
        }
    }

    /// <summary>Creates the symbol folder if needed, with an example in it when it is empty.</summary>
    public string PrepareSymbolFolder()
    {
        Directory.CreateDirectory(SymbolFolder);
        if (!Directory.EnumerateFileSystemEntries(SymbolFolder).Any())
        {
            File.WriteAllText(Path.Combine(SymbolFolder, "ExampleValve.json"),
                SymbolFile.Write(SymbolLibrary.Get(SymbolKind.ControlValve)!));
        }

        return SymbolFolder;
    }

    public event Action? SettingsChanged;

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                Current = SettingsSerializer.Deserialize(json, out var problems);
                DebugLog.Write("SettingsStore", $"Loaded settings from {SettingsPath}");
                if (problems.Count > 0) ReportProblems(problems);
            }
            else
            {
                DebugLog.Write("SettingsStore", "No settings file found, using defaults");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write("SettingsStore", $"Failed to load settings: {ex.Message}");
            Current = new();
            ReportProblems([$"The file cannot be read, so all defaults are used: {ex.Message}"]);
        }

        LoadSymbols();
    }

    /// <summary>The next save replaces the file, so what could not be read is kept in a copy.</summary>
    private void ReportProblems(IReadOnlyList<string> problems)
    {
        var copy = SettingsPath + ".bak";
        try
        {
            File.Copy(SettingsPath, copy, overwrite: true);
            Problems = problems.Select(p => $"Settings file: {p}").Append($"The settings file as it was: {copy}").ToList();
        }
        catch (Exception ex)
        {
            DebugLog.Write("SettingsStore", $"Failed to copy the settings file: {ex.Message}");
            Problems = problems.Select(p => $"Settings file: {p}").ToList();
        }

        foreach (var problem in Problems)
            DebugLog.Write("SettingsStore", problem);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var json = SettingsSerializer.Serialize(Current);
            File.WriteAllText(SettingsPath, json);
            DebugLog.Write("SettingsStore", $"Saved settings to {SettingsPath}");
        }
        catch (Exception ex)
        {
            DebugLog.Write("SettingsStore", $"Failed to save settings: {ex.Message}");
        }
    }

    public void Update(UserSettings updated)
    {
        Current = updated;
        Problems = [];
        Save();
        LoadSymbols();
        SettingsChanged?.Invoke();
    }
}
