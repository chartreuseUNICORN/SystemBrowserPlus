using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using Rectangle = System.Windows.Shapes.Rectangle;
using Image = System.Windows.Controls.Image;
using Brush = System.Windows.Media.Brush;

namespace SbPlus.Revit.UI.Controls;

/// <summary>
/// Draws one component symbol and its label. Handed to the MSAGL viewer as the node's label
/// element, which the viewer centres on the node and flips upright.
/// </summary>
internal sealed class SymbolVisual : Canvas
{
    private readonly Node _node;
    private readonly SymbolPlacement _placement;
    private readonly DrawingPalette _palette;

    public SymbolVisual(Node node, SymbolPlacement placement, DrawingPalette palette)
    {
        _node = node;
        _placement = placement;
        _palette = palette;
        // The viewer hit-tests the node outline behind the symbol.
        IsHitTestVisible = false;
        Redraw();
    }

    /// <summary>Rebuilds the drawing after the layout engine changed rotation or label side.</summary>
    public void Redraw()
    {
        Children.Clear();
        if (_placement.Glyph is not { } glyph) return;

        Width = _placement.DrawnWidth;
        Height = _placement.DrawnHeight;
        var stroke = ToBrush(_palette.MapLine(_placement.Stroke));
        var body = ToBrush(_palette.MapFill(_placement.Fill));

        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(90 * _placement.QuarterTurns));
        transform.Children.Add(new TranslateTransform(Width / 2, Height / 2));
        foreach (var image in glyph.Images)
        {
            if ((image.File ?? _placement.TypeImage) is not { } file || LoadImage(file) is not { } source) continue;
            var place = Shifted(image.X - image.Width / 2, image.Y - image.Height / 2, transform);
            // A picture is black on white or black on nothing; it needs its paper on a dark background.
            if (_palette.IsDark)
                Children.Add(new Rectangle { Width = image.Width, Height = image.Height, Fill = Brushes.White, RenderTransform = place });
            Children.Add(new Image
            {
                Source = source,
                Width = image.Width,
                Height = image.Height,
                RenderTransform = place,
            });
        }

        foreach (var path in glyph.Paths)
        {
            Children.Add(new Path
            {
                Data = Geometry.Parse(path.Data),
                Stroke = stroke,
                StrokeThickness = _placement.LineWidth,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = path.Fill switch
                {
                    GlyphFill.Body => body,
                    GlyphFill.Solid => stroke,
                    _ => null,
                },
                RenderTransform = Shifted(path.X, path.Y, transform),
            });
        }

        for (var i = 0; i < glyph.Texts.Count; i++)
        {
            var (x, y) = _placement.Rotated(glyph.Texts[i].X, glyph.Texts[i].Y);
            AddText(_placement.Texts[i], glyph.Texts[i].Size, x, y);
        }

        if (_placement.LabelWidth > 0)
        {
            var (x, y) = _placement.LabelOffset;
            AddText(_node.LabelText, _node.Label.FontSize, x, y);
        }
    }

    /// <summary>Measures a label the way it is drawn; the layout engine reserves this much room.</summary>
    public static (double Width, double Height) Measure(string text, double fontSize)
    {
        var size = CreateText(text, fontSize).DesiredSize;
        return (size.Width, size.Height);
    }

    private static System.Windows.Media.Transform Shifted(double x, double y, System.Windows.Media.Transform then)
    {
        if (x == 0 && y == 0) return then;
        var group = new TransformGroup();
        group.Children.Add(new TranslateTransform(x, y));
        group.Children.Add(then);
        return group;
    }

    private static BitmapImage? LoadImage(string file)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            // Load now and let go of the file, so it can be edited while the pane is open.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            DebugLog.Write("SymbolVisual", $"Picture {file} not drawn: {ex.Message}");
            return null;
        }
    }

    private void AddText(string text, double fontSize, double x, double y)
    {
        var block = CreateText(text, fontSize);
        block.Foreground = ToBrush(_palette.Text);
        SetLeft(block, Width / 2 + x - block.DesiredSize.Width / 2);
        SetTop(block, Height / 2 + y - block.DesiredSize.Height / 2);
        Children.Add(block);
    }

    private static TextBlock CreateText(string text, double fontSize)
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

    private static Brush ToBrush(Microsoft.Msagl.Drawing.Color c) =>
        Frozen(System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B));

    private static Brush Frozen(System.Windows.Media.Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
