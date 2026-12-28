using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SbPlus.Core.Symbols.Editing;

namespace SbPlus.Revit.UI;

/// <summary>Reads and writes the picture files of the symbol window.</summary>
internal static class PictureFile
{
    /// <summary>Longest side kept; more than any symbol is ever drawn with.</summary>
    private const int LongestSide = 2048;

    /// <summary>Reads a PNG, JPEG or BMP, upright and not larger than needed. The file is closed again.</summary>
    /// <exception cref="NotSupportedException">It is another kind of file.</exception>
    /// <remarks>Damaged files make the Windows decoders throw many kinds of exceptions.</remarks>
    public static (PixelImage Picture, bool IsJpeg) Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        // Without the color profile, because a damaged one stops the whole picture from loading.
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder or BmpBitmapDecoder))
            throw new NotSupportedException("Only PNG, JPEG and BMP pictures can be used.");

        var frame = decoder.Frames[0];
        var upright = Turned(Reduced(frame, LongestSide), decoder is JpegBitmapDecoder ? Orientation(frame) : 1);
        return (ToPixels(upright), decoder is JpegBitmapDecoder);
    }

    public static void WritePng(PixelImage picture, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmap(picture)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static BitmapSource ToBitmap(PixelImage picture)
    {
        var bitmap = BitmapSource.Create(
            picture.Width, picture.Height, 96, 96, PixelFormats.Bgra32, null, picture.Bgra, picture.Width * 4);
        bitmap.Freeze(); // so that it can be made on another thread
        return bitmap;
    }

    /// <summary>The same picture with its longest side at most this many pixels.</summary>
    public static PixelImage Reduce(PixelImage picture, int longestSide) =>
        Math.Max(picture.Width, picture.Height) <= longestSide ? picture : ToPixels(Reduced(ToBitmap(picture), longestSide));

    private static BitmapSource Reduced(BitmapSource bitmap, int longestSide)
    {
        var scale = (double)longestSide / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
        if (scale >= 1) return bitmap;
        // Multiplied by alpha while it is scaled, else the hidden color of transparent pixels bleeds into the edges.
        return new TransformedBitmap(
            new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0), new ScaleTransform(scale, scale));
    }

    private static PixelImage ToPixels(BitmapSource bitmap)
    {
        var image = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return new PixelImage(image.PixelWidth, image.PixelHeight, pixels);
    }

    /// <summary>The EXIF orientation, 1 to 8; phones store photos on their side and note it here.</summary>
    private static int Orientation(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata data && data.GetQuery("System.Photo.Orientation") is ushort value ? value : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            return 1; // unreadable data about the picture is no reason to refuse it
        }
    }

    private static BitmapSource Turned(BitmapSource bitmap, int orientation)
    {
        var angle = orientation switch { 3 => 180, 5 or 6 => 90, 7 or 8 => 270, _ => 0 };
        if (angle != 0) bitmap = new TransformedBitmap(bitmap, new RotateTransform(angle));
        return orientation switch
        {
            2 or 5 or 7 => new TransformedBitmap(bitmap, new ScaleTransform(-1, 1)),
            4 => new TransformedBitmap(bitmap, new ScaleTransform(1, -1)),
            _ => bitmap,
        };
    }
}
