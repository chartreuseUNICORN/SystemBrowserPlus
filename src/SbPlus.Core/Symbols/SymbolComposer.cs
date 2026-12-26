using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>Attaches a <see cref="SymbolPlacement"/> to every node of an adapted drawing graph.</summary>
public static class SymbolComposer
{
    /// <summary>
    /// No-op (returns false) when the discipline has component symbols turned off; the graph
    /// is then laid out and drawn by the MSAGL viewer exactly as before.
    /// </summary>
    public static bool Attach(Graph drawing, SystemGraph system, DisciplineSettings? settings)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(system);

        var ds = settings ?? new DisciplineSettings();
        if (!ds.UseComponentSymbols) return false;

        foreach (var node in system.Nodes)
        {
            var msagl = drawing.FindNode(node.Id);
            if (msagl is null) continue;

            var style = SymbolResolver.Resolve(node, ds);
            var glyph = SymbolLibrary.Get(style.Symbol);
            if (glyph is null)
            {
                msagl.UserData = new SymbolPlacement { Symbol = SymbolKind.Plain, Snap = style.Snap, RunIn = style.RunIn };
                continue;
            }

            var onCriticalPath = system.CriticalPath?.ElementIds.Contains(node.ElementId) == true;
            var stroke = msagl.Attr.Color;
            if (glyph.IsLine && !onCriticalPath && msagl.Edges.FirstOrDefault() is { } line)
                stroke = line.Attr.Color;

            var label = EffectiveConfigResolver.Resolve(node.Kind, node.Category, ds, node.Role).Label;
            var userLabel = node.Category is not null
                && ds.CategoryOverrides.TryGetValue(node.Category, out var over) && over.LabelFormat is not null;

            msagl.UserData = new SymbolPlacement
            {
                Symbol = style.Symbol,
                Glyph = glyph,
                Snap = style.Snap,
                RunIn = style.RunIn,
                Stroke = stroke,
                Fill = msagl.Attr.FillColor,
                LineWidth = onCriticalPath ? 3 : glyph.IsLine ? 1 : 1.5,
                ShowLabel = label.Visible && (userLabel || !glyph.HideDefaultLabel),
            };

            // The node outline becomes an invisible rectangle around the symbol: it is what the
            // viewer hit-tests, and what selection highlighting fills behind the symbol.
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
}
