using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using Point = System.Windows.Point;
using Color = Microsoft.Msagl.Drawing.Color;

namespace SbPlus.Revit.UI.Controls;

/// <summary>A symbol ready to be drawn: pictures loaded, colors worked out. Colors are those on paper.</summary>
/// <param name="Images">The picture for each of the symbol's images, null where there is none.</param>
/// <param name="Origin">The centre of the symbol in drawing coordinates.</param>
public sealed record SymbolDrawing(
    SymbolGlyph Glyph, IReadOnlyList<ImageSource?> Images, Color Outline, Color Fill, SketchPoint Origin = default);

/// <summary>Where a symbol is shown.</summary>
public enum SymbolLook { Light, Dark, CriticalPath }

/// <summary>Shows a symbol as the pane would draw it, scaled to fit.</summary>
public class SymbolPreview : Canvas
{
    public static readonly DependencyProperty DrawingProperty = DependencyProperty.Register(
        nameof(Drawing), typeof(SymbolDrawing), typeof(SymbolPreview), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(
        nameof(Look), typeof(SymbolLook), typeof(SymbolPreview), new PropertyMetadata(SymbolLook.Light, OnChanged));

    /// <summary>Holds the symbol. The rest of the canvas stays through a redraw, as a field with the focus must.</summary>
    private readonly Canvas _symbol = new() { IsHitTestVisible = false };

    public SymbolPreview()
    {
        ClipToBounds = true;
        Children.Add(_symbol);
    }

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

    /// <summary>Where the centre of the symbol is on this canvas.</summary>
    protected Point Center { get; private set; }

    /// <summary>Colors the symbol was last drawn with.</summary>
    protected DrawingPalette Palette { get; private set; } = DrawingPalette.Light;

    /// <summary>Room left free at the sides and at the top and bottom.</summary>
    protected virtual Size Room => new(8, 8);

    /// <summary>How large to show the symbol and where its centre goes; here as large as fits.</summary>
    protected virtual (double Scale, Point Center) PlaceSymbol(SymbolDrawing drawing) =>
        (FittingScale(drawing.Glyph.Width, drawing.Glyph.Height), new Point(ActualWidth / 2, ActualHeight / 2));

    protected double FittingScale(double width, double height) => Math.Max(0.01, Math.Min(
        (ActualWidth - 2 * Room.Width) / width, (ActualHeight - 2 * Room.Height) / height));

    protected virtual void Redraw()
    {
        _symbol.Children.Clear();
        var shown = Look == SymbolLook.Dark ? DrawingPalette.Dark : DrawingPalette.Light;
        Background = GlyphDrawing.ToBrush(shown.Background);
        if (Drawing is not { } drawing || ActualWidth <= 0 || ActualHeight <= 0) return;

        var glyph = drawing.Glyph;
        (Scale, Center) = PlaceSymbol(drawing);

        var images = glyph.Images.Zip(drawing.Images, (image, source) => (Image: image, Source: source))
            .Where(i => i.Source is not null)
            .Select(i => (i.Image, i.Source!))
            .ToList();
        Palette = GlyphDrawing.PaletteFor(images, shown);

        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(Scale, Scale));
        transform.Children.Add(new TranslateTransform(Center.X, Center.Y));
        var symbol = new Canvas { RenderTransform = transform, IsHitTestVisible = false };
        var critical = Look == SymbolLook.CriticalPath;
        var place = GlyphDrawing.Draw(symbol, glyph, images, System.Windows.Media.Transform.Identity,
            critical ? MsaglGraphAdapter.CriticalPathColor : drawing.Outline, drawing.Fill, critical ? 3 : 1.5, Palette);
        // What is filled in from the model later is shown as it is written in the symbol file.
        foreach (var text in glyph.Texts)
            place.Union(GlyphDrawing.AddText(symbol, text.Format, text.Size, text.X, text.Y, Palette.Text));

        if (Palette != shown) ShowPaper(symbol, place);
        _symbol.Children.Add(symbol);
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
