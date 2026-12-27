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
using Pen = System.Windows.Media.Pen;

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
        var images = glyph.Images
            .Select(image => (Image: image, Source: (image.File ?? _placement.TypeImage) is { } file ? LoadImage(file) : null))
            .Where(i => i.Source is not null)
            .ToList();

        // A picture is black on white or black on nothing, so in the dark its symbol keeps its paper: paper colors
        // for all of it, on a white sheet that also covers whatever reaches past the symbol's own size.
        var palette = images.Count > 0 ? DrawingPalette.Light : _palette;
        var sheet = new Rect(0, 0, Width, Height);

        var stroke = ToBrush(palette.MapLine(_placement.Stroke));
        var body = ToBrush(palette.MapFill(_placement.Fill));

        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(90 * _placement.QuarterTurns));
        transform.Children.Add(new TranslateTransform(Width / 2, Height / 2));
        foreach (var (image, source) in images)
        {
            var place = Shifted(image.X - image.Width / 2, image.Y - image.Height / 2, transform);
            sheet.Union(place.TransformBounds(new Rect(0, 0, image.Width, image.Height)));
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
            var data = Geometry.Parse(path.Data);
            var place = Shifted(path.X, path.Y, transform);
            sheet.Union(place.TransformBounds(data.GetRenderBounds(new Pen(stroke, _placement.LineWidth))));
            Children.Add(new Path
            {
                Data = data,
                Stroke = stroke,
                StrokeThickness = _placement.LineWidth,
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

        for (var i = 0; i < glyph.Texts.Count; i++)
        {
            var (x, y) = _placement.Rotated(glyph.Texts[i].X, glyph.Texts[i].Y);
            sheet.Union(AddText(_placement.Texts[i], glyph.Texts[i].Size, x, y, palette.Text));
        }

        if (_placement.LabelWidth > 0)
        {
            var (x, y) = _placement.LabelOffset;
            var label = new Rect(
                Width / 2 + x - _placement.LabelWidth / 2, Height / 2 + y - _placement.LabelHeight / 2,
                _placement.LabelWidth, _placement.LabelHeight);
            // A label that a picture symbol reaches under goes on the sheet as well.
            var onSheet = images.Count > 0 && sheet.IntersectsWith(label);
            AddText(_node.LabelText, _node.Label.FontSize, x, y, onSheet ? palette.Text : _palette.Text);
            if (onSheet) sheet.Union(label);
        }

        if (images.Count > 0 && _palette.IsDark)
        {
            var paper = new Rectangle { Width = sheet.Width, Height = sheet.Height, Fill = ToBrush(palette.Background) };
            SetLeft(paper, sheet.X);
            SetTop(paper, sheet.Y);
            Children.Insert(0, paper);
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

    private Rect AddText(string text, double fontSize, double x, double y, Microsoft.Msagl.Drawing.Color color)
    {
        var block = CreateText(text, fontSize);
        block.Foreground = ToBrush(color);
        var place = new Rect(
            new System.Windows.Point(Width / 2 + x - block.DesiredSize.Width / 2, Height / 2 + y - block.DesiredSize.Height / 2),
            block.DesiredSize);
        SetLeft(block, place.X);
        SetTop(block, place.Y);
        Children.Add(block);
        return place;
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
