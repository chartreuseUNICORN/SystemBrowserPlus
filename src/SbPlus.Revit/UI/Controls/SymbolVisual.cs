using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;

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
            .Select(image => (Image: image, Source: (image.File ?? _placement.TypeImage) is { } file ? GlyphDrawing.LoadImage(file) : null))
            .Where(i => i.Source is not null)
            .Select(i => (i.Image, Source: (ImageSource)i.Source!))
            .ToList();

        // On a sheet of paper, everything has paper colors. The sheet also covers whatever reaches past the symbol's own size.
        var palette = GlyphDrawing.PaletteFor(images, _palette);
        var hasSheet = palette != _palette;
        var sheet = new Rect(0, 0, Width, Height);

        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(90 * _placement.QuarterTurns));
        transform.Children.Add(new TranslateTransform(Width / 2, Height / 2));
        sheet.Union(GlyphDrawing.Draw(this, glyph, images, transform, _placement.Stroke, _placement.Fill, _placement.LineWidth, palette));

        for (var i = 0; i < glyph.Texts.Count; i++)
        {
            var (x, y) = _placement.Rotated(glyph.Texts[i].X, glyph.Texts[i].Y);
            sheet.Union(GlyphDrawing.AddText(this, _placement.Texts[i], glyph.Texts[i].Size, Width / 2 + x, Height / 2 + y, palette.Text));
        }

        if (_placement.LabelWidth > 0)
        {
            var (x, y) = _placement.LabelOffset;
            var label = new Rect(
                Width / 2 + x - _placement.LabelWidth / 2, Height / 2 + y - _placement.LabelHeight / 2,
                _placement.LabelWidth, _placement.LabelHeight);
            // A label that a picture symbol reaches under goes on the sheet as well.
            var onSheet = hasSheet && sheet.IntersectsWith(label);
            GlyphDrawing.AddText(this, _node.LabelText, _node.Label.FontSize, Width / 2 + x, Height / 2 + y, onSheet ? palette.Text : _palette.Text);
            if (onSheet) sheet.Union(label);
        }

        if (hasSheet) GlyphDrawing.AddSheet(this, sheet, palette);
    }

    /// <summary>Measures a label the way it is drawn; the layout engine reserves this much room.</summary>
    public static (double Width, double Height) Measure(string text, double fontSize)
    {
        var size = GlyphDrawing.CreateText(text, fontSize).DesiredSize;
        return (size.Width, size.Height);
    }
}
