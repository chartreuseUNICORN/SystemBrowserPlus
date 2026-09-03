using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Settings;

public class EffectiveConfigResolverTests
{
    [Fact]
    public void NoOverride_ReturnsDefault()
    {
        var settings = new DisciplineSettings();

        var result = EffectiveConfigResolver.Resolve(NodeKind.Equipment, "Pipes", settings);

        Assert.Equal(NodeSymbolCatalog.Get(NodeKind.Equipment), result);
    }

    [Fact]
    public void ShapeOverride_ReplacesShape()
    {
        var defaultConfig = NodeSymbolCatalog.Get(NodeKind.Equipment);
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Pipes"] = new CategorySymbolConfig { Shape = SymbolShape.RoundedBox },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.Equipment, "Pipes", settings);

        Assert.Equal(SymbolShape.RoundedBox, result.Shape);
        Assert.Equal(defaultConfig.FillColor, result.FillColor);
        Assert.Equal(defaultConfig.OutlineColor, result.OutlineColor);
    }

    [Fact]
    public void LabelFormatOverride_ReplacesFormat()
    {
        var defaultConfig = NodeSymbolCatalog.Get(NodeKind.InlineComponent);
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Duct Accessories"] = new CategorySymbolConfig { LabelFormat = "{Mark}" },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.InlineComponent, "Duct Accessories", settings);

        Assert.Equal("{Mark}", result.Label.Format);
        Assert.Equal(defaultConfig.Label.FallbackFormat, result.Label.FallbackFormat);
    }

    [Fact]
    public void NullCategory_ReturnsDefault()
    {
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Pipes"] = new CategorySymbolConfig { Shape = SymbolShape.RoundedBox },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.Equipment, null, settings);

        Assert.Equal(NodeSymbolCatalog.Get(NodeKind.Equipment), result);
    }

    [Fact]
    public void NullSettings_ReturnsDefault()
    {
        var result = EffectiveConfigResolver.Resolve(NodeKind.Equipment, "Pipes", null);

        Assert.Equal(NodeSymbolCatalog.Get(NodeKind.Equipment), result);
    }

    [Fact]
    public void UnknownCategory_ReturnsDefault()
    {
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Pipes"] = new CategorySymbolConfig { Shape = SymbolShape.RoundedBox },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.Equipment, "NonExistent", settings);

        Assert.Equal(NodeSymbolCatalog.Get(NodeKind.Equipment), result);
    }

    [Fact]
    public void LabelFormatOverride_MakesInvisibleNodeVisible()
    {
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Ducts"] = new CategorySymbolConfig { LabelFormat = "{Size}" },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.Segment, "Ducts", settings);

        Assert.True(result.Label.Visible);
        Assert.Equal("{Size}", result.Label.Format);
    }

    [Fact]
    public void NoLabelOverride_PreservesInvisible()
    {
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
            {
                ["Ducts"] = new CategorySymbolConfig { Shape = SymbolShape.RoundedBox },
            },
        };

        var result = EffectiveConfigResolver.Resolve(NodeKind.Segment, "Ducts", settings);

        Assert.False(result.Label.Visible);
    }
}
