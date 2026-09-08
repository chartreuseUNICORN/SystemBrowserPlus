using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Settings;

public static class EffectiveConfigResolver
{
    /// <summary>
    /// Layers the symbol configuration for a node: kind default, then the
    /// <paramref name="role"/> override, then the category override (category wins).
    /// Symbol-only kinds (see <see cref="NodeSymbolConfig.SymbolOnly"/>) ignore label
    /// overrides from the category layer; their label stays hidden.
    /// </summary>
    public static NodeSymbolConfig Resolve(
        NodeKind kind, string? category, DisciplineSettings? settings,
        NodeRole role = NodeRole.None)
    {
        var baseConfig = NodeSymbolCatalog.Get(kind);

        if (NodeSymbolCatalog.GetRoleOverride(role) is { } roleOver)
        {
            baseConfig = baseConfig with
            {
                Shape = roleOver.Shape,
                FillColor = roleOver.FillColor,
                OutlineColor = roleOver.OutlineColor,
            };
        }

        if (settings is null || category is null
            || !settings.CategoryOverrides.TryGetValue(category, out var over))
            return baseConfig;

        return baseConfig with
        {
            Shape = over.Shape ?? baseConfig.Shape,
            FillColor = over.FillColor ?? baseConfig.FillColor,
            OutlineColor = over.OutlineColor ?? baseConfig.OutlineColor,
            Label = baseConfig.SymbolOnly
                ? baseConfig.Label
                : baseConfig.Label with
                {
                    Format = over.LabelFormat ?? baseConfig.Label.Format,
                    FallbackFormat = over.LabelFallbackFormat ?? baseConfig.Label.FallbackFormat,
                    Visible = over.LabelFormat is not null || baseConfig.Label.Visible,
                },
        };
    }
}
