namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// A picture in memory: four bytes a pixel in the order blue, green, red, alpha, rows from the top
/// without padding, colours not multiplied by alpha (WPF's <c>PixelFormats.Bgra32</c>).
/// </summary>
public sealed record PixelImage(int Width, int Height, byte[] Bgra);
