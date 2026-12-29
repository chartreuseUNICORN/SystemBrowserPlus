using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>Attaches a <see cref="SymbolPlacement"/> to every node of an adapted drawing graph.</summary>
public static class SymbolComposer
{
    /// <summary>
    /// No-op (returns false) when the discipline has component symbols turned off; the graph
    /// is then laid out and drawn by the MSAGL viewer exactly as before.
    /// </summary>
    public static bool Attach(Graph drawing, SystemGraph system, DisciplineSettings? settings, SymbolCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(system);

        catalog ??= SymbolCatalog.BuiltIn;
        var ds = settings ?? new DisciplineSettings();
        if (!ds.UseComponentSymbols) return false;

        // Boards show their inside only in the one-line, which puts what they feed below its own breaker.
        var oneLine = ds.OneLine.Detail == OneLineDetail.Protection
            ? ConstructivePlan.Of(drawing)?.Placer as OneLineLayout
            : null;
        var boards = new Dictionary<string, Switchboard>();

        foreach (var node in system.Nodes)
        {
            var msagl = drawing.FindNode(node.Id);
            if (msagl is null) continue;

            var style = SymbolResolver.Resolve(node, ds, catalog);
            var glyph = catalog.Get(style.Symbol);
            var board = glyph is null && oneLine is not null && style.Symbol == nameof(SymbolKind.Switchboard)
                ? Switchboard.For(system, node, ds.OneLine, catalog)
                : null;
            if (board is not null)
            {
                boards[node.Id] = board;
                glyph = board.Draw(board.SideBySide()).Glyph;
            }

            if (glyph is null)
            {
                var ownLabel = node.Kind == NodeKind.Junction ? DrawAsBox(msagl, node, ds) : null;
                msagl.UserData = new SymbolPlacement
                {
                    Component = node, Symbol = nameof(SymbolKind.Plain), Snap = style.Snap, RunIn = style.RunIn, OwnLabel = ownLabel,
                };
                continue;
            }

            var typeImage = node.Metadata.GetValueOrDefault(SymbolResolver.TypeImageKey) as string;
            if (typeImage is null && glyph is { Paths.Count: 0, Images.Count: > 0 } && glyph.Images.All(i => i.File is null))
                glyph = glyph with { Paths = [Frame(glyph)] };

            var onCriticalPath = system.CriticalPath?.ElementIds.Contains(node.ElementId) == true;
            var stroke = msagl.Attr.Color;
            var fill = msagl.Attr.FillColor;
            if (SymbolPalette.For(style.Symbol) is { } colors)
            {
                var own = node.Category is not null ? ds.CategoryOverrides.GetValueOrDefault(node.Category) : null;
                fill = MsaglGraphAdapter.ToMsaglColor(own?.FillColor ?? colors.Fill);
                if (!onCriticalPath) stroke = MsaglGraphAdapter.ToMsaglColor(own?.OutlineColor ?? colors.Outline);
            }

            if (catalog.CustomNames.Contains(style.Symbol, StringComparer.OrdinalIgnoreCase))
            {
                // The user's own symbols: a category override, then the symbol's colour, then Object Styles.
                var own = node.Category is not null ? ds.CategoryOverrides.GetValueOrDefault(node.Category) : null;
                if (own?.FillColor is null && ColorOf(glyph.FillColor, node, SymbolResolver.StyleFillKey) is { } ownFill) fill = ownFill;
                if (!onCriticalPath && own?.OutlineColor is null && ColorOf(glyph.OutlineColor, node, SymbolResolver.StyleOutlineKey) is { } ownLine)
                    stroke = ownLine;
            }

            if (glyph.IsLine && !onCriticalPath && msagl.Edges.FirstOrDefault() is { } line)
                stroke = line.Attr.Color;

            var label = EffectiveConfigResolver.Resolve(node.Kind, node.Category, ds, node.Role).Label;
            var userLabel = node.Category is not null
                && ds.CategoryOverrides.TryGetValue(node.Category, out var over) && over.LabelFormat is not null;

            var placement = new SymbolPlacement
            {
                Component = node,
                Symbol = style.Symbol,
                Glyph = glyph,
                Board = board,
                Link = SymbolResolver.LinkOf(node, catalog) is { } link && link.Symbol.Equals(style.Symbol, StringComparison.OrdinalIgnoreCase) ? link : null,
                Snap = style.Snap,
                RunIn = style.RunIn,
                Stroke = stroke,
                Fill = fill,
                LineWidth = glyph.IsLine ? MsaglGraphAdapter.LineWidth : onCriticalPath ? 3 : 1.5,
                ShowLabel = label.Visible && (userLabel || !glyph.HideDefaultLabel),
                TypeImage = typeImage,
                WideConnector = node.Metadata.GetValueOrDefault(SymbolResolver.WideConnectorKey) as int?,
            };
            placement.UpdateTexts(node, markMissing: false);
            msagl.UserData = placement;

            // The node outline becomes an invisible rectangle around the symbol: it is what the
            // viewer hit-tests, and what the selection border goes around.
            msagl.Attr.Shape = Shape.Box;
            msagl.Attr.XRadius = 0;
            msagl.Attr.YRadius = 0;
            msagl.Attr.LabelMargin = 0;
            msagl.Attr.LineWidth = 1;
            msagl.Attr.Color = Color.Transparent;
            msagl.Attr.FillColor = Color.Transparent;
        }

        if (oneLine is not null) oneLine.Boards = boards;
        return true;
    }

    /// <summary>
    /// A junction without a symbol would be a black dot without a label, the mark of a branch point.
    /// As a component of its own it gets the labelled box of any other fitting.
    /// </summary>
    /// <returns>The label it shows, which is not the one of its kind.</returns>
    private static LabelDef DrawAsBox(Node drawn, SysNode node, DisciplineSettings settings)
    {
        var config = EffectiveConfigResolver.Resolve(NodeKind.InlineComponent, node.Category, settings);
        var (outline, width) = (drawn.Attr.Color, drawn.Attr.LineWidth);
        drawn.Label.FontSize = Label.DefaultFontSize;
        drawn.Label.FontColor = Color.Black;
        drawn.LabelText = LabelResolver.Resolve(node, config.Label);
        MsaglGraphAdapter.ApplyNodeStyle(drawn, config);
        if (outline == MsaglGraphAdapter.CriticalPathColor)
        {
            drawn.Attr.Color = outline;
            drawn.Attr.LineWidth = width;
        }

        return config.Label;
    }

    private static Color? ColorOf(string? own, SysNode node, string styleKey) =>
        (own ?? node.Metadata.GetValueOrDefault(styleKey) as string) is { } hex 
        && MsaglGraphAdapter.TryParseColorHex(hex, out var r, out var g, out var b)
            ? new Color(r, g, b)
            : null;

    /// <summary>Stands in for a type image the family does not have, so the component stays visible.</summary>
    private static GlyphPath Frame(SymbolGlyph glyph)
    {
        double w = glyph.Width / 2, h = glyph.Height / 2;
        return new GlyphPath(NumberText.Invariant($"M {-w} {-h} L {w} {-h} L {w} {h} L {-w} {h} Z"), GlyphFill.Body);
    }
}
