using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using Brush = System.Windows.Media.Brush;
using Color = Microsoft.Msagl.Drawing.Color;
using Image = System.Windows.Controls.Image;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using Size = System.Windows.Size;
using Transform = System.Windows.Media.Transform;

namespace SbPlus.Revit.UI.Controls;

/// <summary>Puts the parts of a symbol on a canvas, the same way in the pane and in the symbol window.</summary>
internal static class GlyphDrawing
{
    /// <summary>
    /// The colors to draw a symbol with. A picture is black on white or black on nothing, so in the dark its symbol
    /// keeps its paper: paper colors for all of it, on a white sheet. A recolored picture follows the lines instead.
    /// </summary>
    public static DrawingPalette PaletteFor(IEnumerable<(GlyphImage Image, ImageSource Source)> images, DrawingPalette shown) =>
        images.Any(i => !i.Image.Recolor) ? DrawingPalette.Light : shown;

    /// <summary>Draws the pictures and lines of a symbol and returns the room they take.</summary>
    /// <param name="transform">From the symbol's own coordinates to the canvas.</param>
    public static Rect Draw(
        Canvas canvas, SymbolGlyph glyph, IEnumerable<(GlyphImage Image, ImageSource Source)> images, Transform transform,
        Color outline, Color fill, double lineWidth, DrawingPalette palette)
    {
        var bounds = Rect.Empty;
        var stroke = ToBrush(palette.MapLine(outline));
        var body = ToBrush(palette.MapFill(fill));

        foreach (var (image, source) in images)
        {
            var place = Shifted(image.X - image.Width / 2, image.Y - image.Height / 2, transform);
            bounds.Union(place.TransformBounds(new Rect(0, 0, image.Width, image.Height)));
            FrameworkElement picture = image.Recolor
                ? new Rectangle { Fill = stroke, OpacityMask = new ImageBrush(source) { Stretch = Stretch.Uniform } }
                : new Image { Source = source };
            picture.Width = image.Width;
            picture.Height = image.Height;
            picture.RenderTransform = place;
            canvas.Children.Add(picture);
        }

        foreach (var path in glyph.Paths)
        {
            var data = Geometry.Parse(path.Data);
            var place = Shifted(path.X, path.Y, transform);
            bounds.Union(place.TransformBounds(data.GetRenderBounds(new Pen(stroke, lineWidth))));
            canvas.Children.Add(new Path
            {
                Data = data,
                Stroke = stroke,
                StrokeThickness = lineWidth,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = path.Fill switch
                {
                    GlyphFill.Body => body,
                    GlyphFill.Solid => stroke,
                    _ => null,
                },
                RenderTransform = place,
            });
        }

        return bounds;
    }

    /// <summary>Puts a sheet of paper behind everything on the canvas.</summary>
    public static void AddSheet(Canvas canvas, Rect place, DrawingPalette palette)
    {
        var sheet = new Rectangle { Width = place.Width, Height = place.Height, Fill = ToBrush(palette.Background) };
        Canvas.SetLeft(sheet, place.X);
        Canvas.SetTop(sheet, place.Y);
        canvas.Children.Insert(0, sheet);
    }

    /// <summary>Adds text centred on a point of the canvas and returns the room it takes.</summary>
    public static Rect AddText(Canvas canvas, string text, double fontSize, double x, double y, Color color)
    {
        var block = CreateText(text, fontSize);
        block.Foreground = ToBrush(color);
        var place = new Rect(new Point(x - block.DesiredSize.Width / 2, y - block.DesiredSize.Height / 2), block.DesiredSize);
        Canvas.SetLeft(block, place.X);
        Canvas.SetTop(block, place.Y);
        canvas.Children.Add(block);
        return place;
    }

    public static TextBlock CreateText(string text, double fontSize)
    {
        var block = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily(Microsoft.Msagl.Drawing.Label.DefaultFontName),
            FontSize = fontSize,
            TextAlignment = System.Windows.TextAlignment.Center,
        };
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return block;
    }

    public static BitmapImage? LoadImage(string file)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            // Load now and let go of the file, so it can be edited while the pane is open.
            image.CacheOption = BitmapCacheOption.OnLoad;
            // A damaged color profile would stop the whole picture from loading.
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) // Damaged files make the Windows decoders throw almost anything.
        {
            DebugLog.Write("SymbolVisual", $"Picture {file} not drawn: {ex.Message}");
            return null;
        }
    }

    public static Brush ToBrush(Color c)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    private static Transform Shifted(double x, double y, Transform then)
    {
        if (x == 0 && y == 0) return then;
        var group = new TransformGroup();
        group.Children.Add(new TranslateTransform(x, y));
        group.Children.Add(then);
        return group;
    }
}
