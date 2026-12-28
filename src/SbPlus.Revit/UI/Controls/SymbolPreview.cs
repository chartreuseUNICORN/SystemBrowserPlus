using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;
using Color = Microsoft.Msagl.Drawing.Color;

namespace SbPlus.Revit.UI.Controls;

/// <summary>A symbol ready to be drawn: pictures loaded, colors worked out. Colors are those on paper.</summary>
/// <param name="Images">The picture for each of the symbol's images, null where there is none.</param>
public sealed record SymbolDrawing(SymbolGlyph Glyph, IReadOnlyList<ImageSource?> Images, Color Outline, Color Fill);

/// <summary>Where a symbol is shown.</summary>
public enum SymbolLook { Light, Dark, CriticalPath }

/// <summary>Shows a symbol as the pane would draw it, scaled to fit.</summary>
public class SymbolPreview : Canvas
{
    public static readonly DependencyProperty DrawingProperty = DependencyProperty.Register(
        nameof(Drawing), typeof(SymbolDrawing), typeof(SymbolPreview), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(
        nameof(Look), typeof(SymbolLook), typeof(SymbolPreview), new PropertyMetadata(SymbolLook.Light, OnChanged));

    public SymbolPreview() => ClipToBounds = true;

    public SymbolDrawing? Drawing
    {
        get => (SymbolDrawing?)GetValue(DrawingProperty);
        set => SetValue(DrawingProperty, value);
    }

    public SymbolLook Look
    {
        get => (SymbolLook)GetValue(LookProperty);
        set => SetValue(LookProperty, value);
    }

    /// <summary>Screen units per unit of the symbol.</summary>
    protected double Scale { get; private set; } = 1;

    /// <summary>Colors the symbol was last drawn with.</summary>
    protected DrawingPalette Palette { get; private set; } = DrawingPalette.Light;

    /// <summary>Room left free at the sides and at the top and bottom.</summary>
    protected virtual Size Room => new(8, 8);

    protected virtual void Redraw()
    {
        Children.Clear();
        var shown = Look == SymbolLook.Dark ? DrawingPalette.Dark : DrawingPalette.Light;
        Background = GlyphDrawing.ToBrush(shown.Background);
        if (Drawing is not { } drawing || ActualWidth <= 0 || ActualHeight <= 0) return;

        var glyph = drawing.Glyph;
        Scale = Math.Max(0.01, Math.Min(
            (ActualWidth - 2 * Room.Width) / glyph.Width, (ActualHeight - 2 * Room.Height) / glyph.Height));

        var images = glyph.Images.Zip(drawing.Images, (image, source) => (Image: image, Source: source))
            .Where(i => i.Source is not null)
            .Select(i => (i.Image, i.Source!))
            .ToList();
        Palette = GlyphDrawing.PaletteFor(images, shown);

        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(Scale, Scale));
        transform.Children.Add(new TranslateTransform(ActualWidth / 2, ActualHeight / 2));
        var symbol = new Canvas { RenderTransform = transform, IsHitTestVisible = false };
        var critical = Look == SymbolLook.CriticalPath;
        var place = GlyphDrawing.Draw(symbol, glyph, images, System.Windows.Media.Transform.Identity,
            critical ? MsaglGraphAdapter.CriticalPathColor : drawing.Outline, drawing.Fill, critical ? 3 : 1.5, Palette);
        // What is filled in from the model later is shown as it is written in the symbol file.
        foreach (var text in glyph.Texts)
            place.Union(GlyphDrawing.AddText(symbol, text.Format, text.Size, text.X, text.Y, Palette.Text));

        if (Palette != shown) ShowPaper(symbol, place);
        Children.Add(symbol);
    }

    /// <summary>Called when the symbol keeps its paper colors on a dark background.</summary>
    protected virtual void ShowPaper(Canvas symbol, Rect place)
    {
        place.Union(new Rect(-Drawing!.Glyph.Width / 2, -Drawing.Glyph.Height / 2, Drawing.Glyph.Width, Drawing.Glyph.Height));
        GlyphDrawing.AddSheet(symbol, place, Palette);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Redraw();
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((SymbolPreview)d).Redraw();
}
