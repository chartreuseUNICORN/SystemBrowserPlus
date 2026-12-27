using Microsoft.Msagl.Drawing;

namespace SbPlus.Core.Layout;

/// <summary>
/// Turns the colors a drawing has on white paper into the ones it is shown with. Graphs, symbols and
/// exports always hold paper colors; only the screen goes through a palette. The dark palette swaps
/// black and white and keeps the hue of everything else, so a color means the same in both themes.
/// </summary>
public sealed class DrawingPalette
{
    /// <summary>Lowest contrast (WCAG 2) of lines and symbols against the background.</summary>
    public const double MinLineContrast = 3;

    /// <summary>Lowest contrast (WCAG 2) of text against what is behind it.</summary>
    public const double MinTextContrast = 4.5;

    public static readonly DrawingPalette Light = new(Color.White, isDark: false);
    public static readonly DrawingPalette Dark = new(new Color(30, 30, 30), isDark: true);

    private DrawingPalette(Color background, bool isDark)
    {
        Background = background;
        IsDark = isDark;
    }

    public bool IsDark { get; }
    public Color Background { get; }

    /// <summary>What black text on paper becomes.</summary>
    public Color Text => MapText(Color.Black);

    /// <summary>A line or outline.</summary>
    public Color MapLine(Color paper)
    {
        if (!IsDark || paper.A == 0) return paper;
        return IsNeutral(paper) ? Swap(paper, 1) : Readable(paper, MinLineContrast);
    }

    /// <summary>Text on the background or on a mapped fill.</summary>
    public Color MapText(Color paper)
    {
        if (!IsDark || paper.A == 0) return paper;
        return Readable(IsNeutral(paper) ? Swap(paper, 1) : paper, MinTextContrast);
    }

    /// <summary>The inside of a symbol. A tint stays dark enough for the text that is drawn on it.</summary>
    public Color MapFill(Color paper)
    {
        if (!IsDark || paper.A == 0) return paper;
        var fill = Swap(paper, 0.45); // a pale tint is nearly pure color in HSL; dark, it would glare
        if (IsNeutral(paper)) return fill;

        var (h, s, l) = ToHsl(fill);
        while (l > 0 && Contrast(Text, fill) < MinTextContrast)
        {
            l = Math.Max(0, l - 0.02);
            fill = FromHsl(h, s, l, paper.A);
        }

        return fill;
    }

    /// <summary>
    /// A color that comes from outside the drawing, such as Revit's selection color: used as it is
    /// where it shows on this background, else made darker or lighter until it does.
    /// </summary>
    public Color Readable(Color color, double contrast = MinLineContrast)
    {
        var (h, s, l) = ToHsl(color);
        var end = IsDark ? 1.0 : 0.0;
        while (l != end && Contrast(color, Background) < contrast)
        {
            l = IsDark ? Math.Min(end, l + 0.02) : Math.Max(end, l - 0.02);
            color = FromHsl(h, s, l, color.A);
        }

        return color;
    }

    /// <summary>WCAG 2 contrast ratio of two opaque colors, from 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Mirrors lightness between the background and white: black to white, white to the background.</summary>
    private Color Swap(Color paper, double maxSaturation)
    {
        var (h, s, l) = ToHsl(paper);
        var floor = ToHsl(Background).L;
        return FromHsl(h, Math.Min(s, maxSaturation), floor + (1 - l) * (1 - floor), paper.A);
    }

    private static bool IsNeutral(Color c) =>
        Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 24;

    private static double Luminance(Color c)
    {
        static double Linear(byte v)
        {
            var x = v / 255.0;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, d = max - min;
        if (d == 0) return (0, 0, l);

        var s = d / (1 - Math.Abs(2 * l - 1));
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0)
            : max == g ? (b - r) / d + 2
            : (r - g) / d + 4;
        return (h, s, l);
    }

    private static Color FromHsl(double h, double s, double l, byte alpha)
    {
        var chroma = (1 - Math.Abs(2 * l - 1)) * s;
        var x = chroma * (1 - Math.Abs(h % 2 - 1));
        var (r, g, b) = h switch
        {
            < 1 => (chroma, x, 0.0),
            < 2 => (x, chroma, 0.0),
            < 3 => (0.0, chroma, x),
            < 4 => (0.0, x, chroma),
            < 5 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        var m = l - chroma / 2;
        byte Channel(double v) => (byte)Math.Round(Math.Min(1, Math.Max(0, v + m)) * 255);
        return new Color(alpha, Channel(r), Channel(g), Channel(b));
    }
}
