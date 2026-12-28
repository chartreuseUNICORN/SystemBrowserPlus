using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Msagl.Drawing;
using Xunit;
using SbPlus.Core.Layout;

namespace SbPlus.Core.Tests.Settings;

/// <summary>Reads the pane's theme files as text, so the colors are checked without WPF or Revit.</summary>
public class ThemeContrastTests
{
    private const double Text = 4.5;
    private const double Shape = 3;

    private static readonly string UiFolder = FindUiFolder();

    [Theory]
    [InlineData("LightTheme.xaml")]
    [InlineData("DarkTheme.xaml")]
    public void Theme_IsReadable(string file)
    {
        var theme = Load(file);
        var surfaces = new[] { "SbPanelBackground", "SbToolbarBackground", "SbControlBackground" };

        foreach (var surface in surfaces)
        {
            Check(theme, "SbTextForeground", surface, Text);
            Check(theme, "SbSecondaryText", surface, Text);
            Check(theme, "SbErrorText", surface, Text);
            Check(theme, "SbDisabledText", surface, Text);
            Check(theme, "SbControlBorder", surface, Shape);
            Check(theme, "SbScrollThumb", surface, Shape);
            // A switched-on button has to stand out from the others.
            Check(theme, "SbAccent", surface, Shape);
        }

        Check(theme, "SbTextForeground", "SbControlHover", Text);
        Check(theme, "SbTextForeground", "SbControlPressed", Text);
        Check(theme, "SbTextForeground", "SbAttention", Text);
        Check(theme, "SbAccentText", "SbAccent", Text);
    }

    [Fact]
    public void Themes_DefineEveryKeyThePaneUses()
    {
        var light = Load("LightTheme.xaml").Keys.OrderBy(k => k).ToList();
        Assert.Equal(light, Load("DarkTheme.xaml").Keys.OrderBy(k => k));

        var known = new HashSet<string>(light) { "SbFocusVisual", "SbDropDownToggle" };
        foreach (var file in Directory.GetFiles(UiFolder, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match use in Regex.Matches(File.ReadAllText(file), @"\{DynamicResource (\w+)\}"))
                Assert.True(known.Contains(use.Groups[1].Value), $"{use.Groups[1].Value} in {Path.GetFileName(file)}");
        }
    }

    private static void Check(Dictionary<string, Color> theme, string front, string back, double least)
    {
        var contrast = DrawingPalette.Contrast(theme[front], theme[back]);
        Assert.True(contrast >= least, $"{front} on {back}: {contrast:F2}, needs {least}");
    }

    private static Dictionary<string, Color> Load(string file)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(UiFolder, "Themes", file)).Descendants()
            .Where(e => e.Name.LocalName == "SolidColorBrush")
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e =>
            {
                var hex = e.Attribute("Color")!.Value;
                Assert.Equal(7, hex.Length);
                var rgb = Convert.ToInt32(hex.Substring(1), 16);
                return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            });
    }

    private static string FindUiFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var ui = Path.Combine(folder.FullName, "src", "SbPlus.Revit", "UI");
            if (Directory.Exists(ui)) return ui;
        }

        throw new DirectoryNotFoundException("src/SbPlus.Revit/UI");
    }
}
