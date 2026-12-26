using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Symbols;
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
    private bool _highlighted;

    public SymbolVisual(Node node, SymbolPlacement placement)
    {
        _node = node;
        _placement = placement;
        // The viewer hit-tests the node outline behind the symbol.
        IsHitTestVisible = false;
        Redraw();
    }

    public void SetHighlighted(bool highlighted)
    {
        if (_highlighted == highlighted) return;
        _highlighted = highlighted;
        Redraw();
    }

    /// <summary>Rebuilds the drawing after the layout engine changed rotation or label side.</summary>
    public void Redraw()
    {
        Children.Clear();
        if (_placement.Glyph is not { } glyph) return;

        Width = _placement.DrawnWidth;
        Height = _placement.DrawnHeight;
        var stroke = ToBrush(_placement.Stroke);
        var body = _highlighted ? HighlightBrush : ToBrush(_placement.Fill);

        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(90 * _placement.QuarterTurns));
        transform.Children.Add(new TranslateTransform(Width / 2, Height / 2));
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
                RenderTransform = transform,
            });
        }

        if (glyph.Text is not null)
            AddText(glyph.Text, SymbolSvg.SymbolTextSize, 0, 0);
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

    private static readonly Brush HighlightBrush = Frozen(System.Windows.Media.Color.FromRgb(255, 255, 200));

    private void AddText(string text, double fontSize, double x, double y)
    {
        var block = CreateText(text, fontSize);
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
            Foreground = Brushes.Black,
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
