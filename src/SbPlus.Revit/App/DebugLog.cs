using System.IO;
using System.Runtime.CompilerServices;

namespace SbPlus.Revit.App;

internal static class DebugLog
{
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SystemBrowserPlus", "logs");

    private static readonly string SessionFile = Path.Combine(
        LogDir, $"Debug_{DateTime.Now:yyyyMMdd_HHmmss}.log");

    private static readonly object Lock = new();
    private static bool _initialized;

    public static void Write(
        string component,
        string message,
        [CallerMemberName] string? caller = null)
    {
        try
        {
            if (!_initialized)
            {
                Directory.CreateDirectory(LogDir);
                _initialized = true;
            }

            var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{component}] {caller}: {message}";

            lock (Lock)
            {
                File.AppendAllText(SessionFile, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never crash the host
        }
    }

    public static string FilePath => SessionFile;
}
