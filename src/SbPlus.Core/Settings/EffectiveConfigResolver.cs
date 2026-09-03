using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Settings;

public static class EffectiveConfigResolver
{
    public static NodeSymbolConfig Resolve(
        NodeKind kind, string? category, DisciplineSettings? settings)
    {
        var baseConfig = NodeSymbolCatalog.Get(kind);
        if (settings is null || category is null
            || !settings.CategoryOverrides.TryGetValue(category, out var over))
            return baseConfig;

        return baseConfig with
        {
            Shape = over.Shape ?? baseConfig.Shape,
            FillColor = over.FillColor ?? baseConfig.FillColor,
            OutlineColor = over.OutlineColor ?? baseConfig.OutlineColor,
            Label = baseConfig.Label with
            {
                Format = over.LabelFormat ?? baseConfig.Label.Format,
                FallbackFormat = over.LabelFallbackFormat ?? baseConfig.Label.FallbackFormat,
                Visible = over.LabelFormat is not null || baseConfig.Label.Visible,
            },
        };
    }
}
