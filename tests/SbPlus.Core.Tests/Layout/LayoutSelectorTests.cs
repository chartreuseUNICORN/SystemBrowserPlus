using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class LayoutSelectorTests
{
    private static SystemGraph Graph(Discipline discipline, params string[] classifications)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test", discipline)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, "Chiller");
        foreach (var c in classifications)
            builder.AddClassification(c);
        return builder.Build();
    }

    [Theory]
    [InlineData("SupplyHydronic")]
    [InlineData("ReturnHydronic")]
    [InlineData("OtherPipe")]
    public void HydronicPipingWithAutoOn_ResolvesToProcessLoop(string classification)
    {
        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, classification), new DisciplineSettings());

        Assert.Equal(LayoutDirection.ProcessLoop, result);
    }

    [Fact]
    public void ClassificationMatchIsCaseInsensitive()
    {
        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, "supplyHYDRONIC"), new DisciplineSettings());

        Assert.Equal(LayoutDirection.ProcessLoop, result);
    }

    [Fact]
    public void AutoProcessLayoutOff_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings
        {
            AutoProcessLayout = false,
            Layout = LayoutDirection.SugiyamaTopToBottom,
        };

        var result = LayoutSelector.Resolve(Graph(Discipline.Piping, "SupplyHydronic"), settings);

        Assert.Equal(LayoutDirection.SugiyamaTopToBottom, result);
    }

    [Fact]
    public void NonPipingDisciplineWithHydronicStrings_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaLeftToRight };

        var result = LayoutSelector.Resolve(Graph(Discipline.Duct, "SupplyHydronic"), settings);

        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, result);
    }

    [Fact]
    public void EmptyClassifications_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom };

        var result = LayoutSelector.Resolve(Graph(Discipline.Piping), settings);

        Assert.Equal(LayoutDirection.SugiyamaTopToBottom, result);
    }

    [Fact]
    public void NonHydronicPipingClassification_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaLeftToRight };

        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, "DomesticColdWater"), settings);

        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, result);
    }
}
