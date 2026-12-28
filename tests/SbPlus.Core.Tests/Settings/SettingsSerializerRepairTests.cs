using System.Text.Json;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Settings;

public class SettingsSerializerRepairTests
{
    [Theory]
    [InlineData("\"riserMinDrop\": \"three\"", "disciplines.Piping.riserMinDrop")]
    [InlineData("\"compactLayout\": null", "disciplines.Piping.compactLayout")]
    [InlineData("\"compactLayout\": \"yes\"", "disciplines.Piping.compactLayout")]
    [InlineData("\"layout\": \"Sideways\"", "disciplines.Piping.layout")]
    [InlineData("\"componentRules\": 5", "disciplines.Piping.componentRules")]
    [InlineData("\"componentRules\": [{ \"match\": \"Valve\", \"runIn\": {} }]", "disciplines.Piping.componentRules[0].runIn")]
    [InlineData("\"categoryOverrides\": { \"Pipe Fittings (a.b)\": { \"shape\": \"Star\" } }", "shape")]
    [InlineData("\"categoryOverrides\": { \"Pipes\": { \"fillColor\": { \"r\": 999 } } }", "fillColor")]
    [InlineData("\"oneLine\": { \"depth\": [] }", "disciplines.Piping.oneLine.depth")]
    public void AWrongValueCostsOnlyThatValue(string wrong, string place)
    {
        var json = $$"""
            {
              "colorScheme": "Dark",
              "disciplines": {
                "Piping": { "straightDucts": false, {{wrong}}, "runInLength": 21 },
                "Duct": { "compactLayout": true }
              }
            }
            """;

        var settings = SettingsSerializer.Deserialize(json, out var problems);

        Assert.Contains(place, Assert.Single(problems));
        Assert.Equal(ColorSchemeMode.Dark, settings.ColorScheme);
        Assert.False(settings.GetDiscipline(Discipline.Piping).StraightDucts);
        Assert.Equal(21, settings.GetDiscipline(Discipline.Piping).RunInLength);
        Assert.True(settings.GetDiscipline(Discipline.Duct).CompactLayout);
    }

    [Fact]
    public void EveryWrongValueIsReported()
    {
        var settings = SettingsSerializer.Deserialize(
            """{ "colorScheme": 1.5, "disciplines": { "Duct": { "runInLength": "x", "compactLayout": true }, "Pipng": {} } }""",
            out var problems);

        Assert.Equal(3, problems.Count);
        Assert.True(settings.GetDiscipline(Discipline.Duct).CompactLayout);
    }

    [Fact]
    public void ANullInPlaceOfAListOrGroupGivesTheDefault()
    {
        var settings = SettingsSerializer.Deserialize(
            """{ "disciplines": { "Duct": { "oneLine": null, "componentRules": [null], "categoryOverrides": null }, "Piping": null } }""",
            out var problems);

        Assert.Empty(problems);
        Assert.NotNull(settings.GetDiscipline(Discipline.Duct).OneLine);
        Assert.Empty(settings.GetDiscipline(Discipline.Duct).ComponentRules);
        Assert.Empty(settings.GetDiscipline(Discipline.Duct).CategoryOverrides);
    }

    [Theory]
    [InlineData("{ \"colorScheme\": ")]
    [InlineData("null")]
    [InlineData("[]")]
    public void TextThatIsNoObjectIsRefused(string json) =>
        Assert.ThrowsAny<JsonException>(() => SettingsSerializer.Deserialize(json));
}
