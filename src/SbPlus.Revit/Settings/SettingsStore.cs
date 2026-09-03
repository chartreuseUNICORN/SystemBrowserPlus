using System.IO;
using SbPlus.Core.Settings;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Settings;

public sealed class SettingsStore
{
    private static readonly string SettingsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SystemBrowserPlus");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public UserSettings Current { get; private set; } = new();
    public event Action? SettingsChanged;

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                Current = SettingsSerializer.Deserialize(json);
                DebugLog.Write("SettingsStore", $"Loaded settings from {SettingsPath}");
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
        }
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
        Save();
        SettingsChanged?.Invoke();
    }
}
