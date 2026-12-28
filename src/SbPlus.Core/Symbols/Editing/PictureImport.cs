namespace SbPlus.Core.Symbols.Editing;

/// <summary>How a picture becomes a symbol.</summary>
/// <param name="RemoveBackground">Whether pixels like <paramref name="Background"/> become transparent.</param>
/// <param name="Background">Colour to remove, "#RRGGBB"; null uses the corners of the picture.</param>
/// <param name="Tolerance">0 to 1: how far a colour may be from the background and still go.</param>
/// <param name="Recolor">True makes a stencil that is drawn in the component's line colour; false keeps the picture's colours.</param>
public sealed record PictureOptions(bool RemoveBackground, string? Background, double Tolerance, bool Recolor);

/// <summary>Prepares a picture for use in a symbol. Works on pixels only; reading and writing files is the caller's.</summary>
public static class PictureImport
{
    /// <summary>A longest side below this looks blurred when zoomed in.</summary>
    public const int SmallSide = 256;

    /// <summary>
    /// What to start with: transparent pictures are used as they are, others lose their corner colour,
    /// with more tolerance for a JPEG. Black line art starts as a stencil.
    /// </summary>
    public static PictureOptions Suggest(PixelImage picture, bool isJpeg) => throw new NotImplementedException();

    /// <summary>The picture with the options applied, as saved beside the symbol. The input is left alone.</summary>
    public static PixelImage Apply(PixelImage picture, PictureOptions options) => throw new NotImplementedException();

    /// <summary>
    /// Outer edge of what is visible, as path data in symbol coordinates for <see cref="SymbolGlyph.Outline"/>,
    /// for a picture drawn centred at the given size with its proportions kept. Null when nothing is visible.
    /// </summary>
    public static string? Outline(PixelImage picture, double width, double height) => throw new NotImplementedException();
}
