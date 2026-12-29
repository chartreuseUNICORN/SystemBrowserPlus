using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SbPlus.Revit.App;

namespace SbPlus.Revit.UI;

/// <summary>
/// Gives the title bar of the symbol window its own color, the same in light and dark. Windows 11 takes any
/// color; Windows 10 only a dark title bar. Where neither works the title bar stays as it was.
/// </summary>
internal static class SymbolEditorCaption
{
    private const int UseImmersiveDarkMode = 20, CaptionColor = 35, TextColor = 36;

    // As 0x00BBGGRR: #222933 and white.
    private const int Caption = 0x00332922, CaptionText = 0x00FFFFFF;

    public static void Color(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            // On Windows 11 too, for the buttons on the title bar.
            Set(handle, UseImmersiveDarkMode, 1);
            if (Set(handle, CaptionColor, Caption)) Set(handle, TextColor, CaptionText);
        }
        catch (Exception ex) // Only looks depend on it.
        {
            DebugLog.Write("SymbolEditor", $"Title bar not colored: {ex.Message}");
        }
    }

    private static bool Set(IntPtr window, int attribute, int value) =>
        DwmSetWindowAttribute(window, attribute, ref value, sizeof(int)) == 0;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
