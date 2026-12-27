using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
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

        foreach (var node in system.Nodes)
        {
            var msagl = drawing.FindNode(node.Id);
            if (msagl is null) continue;

            var style = SymbolResolver.Resolve(node, ds, catalog);
            var glyph = catalog.Get(style.Symbol);
            if (glyph is null)
            {
                msagl.UserData = new SymbolPlacement { Component = node, Symbol = nameof(SymbolKind.Plain), Snap = style.Snap, RunIn = style.RunIn };
                continue;
            }

            var typeImage = node.Metadata.GetValueOrDefault(SymbolResolver.TypeImageKey) as string;
            if (typeImage is null && glyph.Paths.Count == 0 && glyph.Images.All(i => i.File is null))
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

        return true;
    }

    /// <summary>Stands in for a type image the family does not have, so the component stays visible.</summary>
    private static GlyphPath Frame(SymbolGlyph glyph)
    {
        double w = glyph.Width / 2, h = glyph.Height / 2;
        return new GlyphPath(NumberText.Invariant($"M {-w} {-h} L {w} {-h} L {w} {h} L {-w} {h} Z"), GlyphFill.Body);
    }
}
