using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Settings;

public class SettingsSerializerRoundTripTests
{
    private static void AssertRoundTrips(UserSettings settings)
    {
        var json = SettingsSerializer.Serialize(settings);
        var roundTripped = SettingsSerializer.Deserialize(json);
        var roundTrippedJson = SettingsSerializer.Serialize(roundTripped);

        Assert.Equal(json, roundTrippedJson);
    }

    [Fact]
    public void EmptySettings_RoundTrips()
    {
        var settings = new UserSettings();

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        var roundTripped = SettingsSerializer.Deserialize(json);

        Assert.Equal(settings.ColorScheme, roundTripped.ColorScheme);
        Assert.Empty(roundTripped.Disciplines);
    }

    [Fact]
    public void WithDisciplineOverrides_RoundTrips()
    {
        var settings = new UserSettings
        {
            Disciplines = new Dictionary<Discipline, DisciplineSettings>
            {
                [Discipline.Piping] = new DisciplineSettings
                {
                    Layout = LayoutDirection.SugiyamaTopToBottom,
                },
            },
        };

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        var roundTripped = SettingsSerializer.Deserialize(json);

        Assert.Equal(
            LayoutDirection.SugiyamaTopToBottom,
            roundTripped.Disciplines[Discipline.Piping].Layout);
    }

    [Fact]
    public void WithCategoryOverrides_RoundTrips()
    {
        var settings = new UserSettings
        {
            Disciplines = new Dictionary<Discipline, DisciplineSettings>
            {
                [Discipline.Duct] = new DisciplineSettings
                {
                    CategoryOverrides = new Dictionary<string, CategorySymbolConfig>
                    {
                        ["Duct Fittings"] = new CategorySymbolConfig
                        {
                            Shape = SymbolShape.Ellipse,
                            LabelFormat = "{Name}",
                        },
                    },
                },
            },
        };

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        var roundTripped = SettingsSerializer.Deserialize(json);

        var over = roundTripped.Disciplines[Discipline.Duct].CategoryOverrides["Duct Fittings"];
        Assert.Equal(SymbolShape.Ellipse, over.Shape);
        Assert.Equal("{Name}", over.LabelFormat);
    }

    [Fact]
    public void ProcessLoopLayout_RoundTrips()
    {
        var settings = new UserSettings
        {
            Disciplines = new Dictionary<Discipline, DisciplineSettings>
            {
                [Discipline.Piping] = new DisciplineSettings
                {
                    Layout = LayoutDirection.ProcessLoop,
                },
            },
        };

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        Assert.Contains("\"layout\": \"ProcessLoop\"", json);

        var roundTripped = SettingsSerializer.Deserialize(json);

        Assert.Equal(
            LayoutDirection.ProcessLoop,
            roundTripped.Disciplines[Discipline.Piping].Layout);
    }

    [Fact]
    public void LegacyJsonWithoutAutoProcessLayout_DefaultsToTrue()
    {
        const string json = """
            {
              "colorScheme": "Dark",
              "disciplines": {
                "Piping": {
                  "layout": "SugiyamaTopToBottom",
                  "categoryOverrides": {}
                }
              }
            }
            """;

        var settings = SettingsSerializer.Deserialize(json);

        Assert.True(settings.Disciplines[Discipline.Piping].AutoProcessLayout);
    }

    [Fact]
    public void LegacyJsonWithoutCompactLayout_DefaultsToFalse()
    {
        const string json = """
            {
              "colorScheme": "Dark",
              "disciplines": {
                "Piping": {
                  "layout": "SugiyamaTopToBottom",
                  "categoryOverrides": {}
                }
              }
            }
            """;

        var settings = SettingsSerializer.Deserialize(json);

        Assert.False(settings.Disciplines[Discipline.Piping].CompactLayout);
    }

    [Fact]
    public void CompactLayout_RoundTrips()
    {
        var settings = new UserSettings
        {
            Disciplines = new Dictionary<Discipline, DisciplineSettings>
            {
                [Discipline.Piping] = new DisciplineSettings
                {
                    CompactLayout = true,
                },
            },
        };

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        Assert.Contains("\"compactLayout\": true", json);

        var roundTripped = SettingsSerializer.Deserialize(json);

        Assert.True(roundTripped.Disciplines[Discipline.Piping].CompactLayout);
    }

    [Fact]
    public void OneLine_RoundTripsAndDefaultsWhenAbsent()
    {
        var oneLine = new OneLineSettings
        {
            Depth = LoadDepth.GroupLoads,
            Spares = SpareDisplay.Count,
            ArrangeByCircuit = false,
            SlotOrder = SlotOrder.OddEven,
            Detail = OneLineDetail.Connections,
            Outline = BoardOutline.Dashed,
            Breaker = "AcmeBreaker",
            BreakerLabel = "{Rating}/{Poles}P",
        };
        var json = SettingsSerializer.Serialize(new UserSettings
        {
            Disciplines = new() { [Discipline.Electrical] = new DisciplineSettings { OneLine = oneLine } },
        });

        Assert.Equal(oneLine, SettingsSerializer.Deserialize(json).GetDiscipline(Discipline.Electrical).OneLine);

        var older = SettingsSerializer.Deserialize("""{ "disciplines": { "Electrical": { "compactLayout": false } } }""");
        Assert.Equal(new OneLineSettings(), older.GetDiscipline(Discipline.Electrical).OneLine);

        // Edited by hand.
        var blank = SettingsSerializer.Deserialize(
            """{ "disciplines": { "Electrical": { "oneLine": { "breaker": null, "breakerLabel": null } } } }""");
        Assert.Equal(new OneLineSettings { BreakerLabel = "" }, blank.GetDiscipline(Discipline.Electrical).OneLine);

        // Written before circuits could be arranged by number.
        var partial = SettingsSerializer.Deserialize(
            """{ "disciplines": { "Electrical": { "oneLine": { "depth": "EveryCircuit", "spares": "Hide" } } } }""");
        var loaded = partial.GetDiscipline(Discipline.Electrical).OneLine;
        Assert.Equal(LoadDepth.EveryCircuit, loaded.Depth);
        Assert.True(loaded.ArrangeByCircuit);
        Assert.Equal(SlotOrder.Numeric, loaded.SlotOrder);
    }

    [Fact]
    public void ColorSchemeMode_RoundTrips()
    {
        var settings = new UserSettings { ColorScheme = ColorSchemeMode.Dark };

        AssertRoundTrips(settings);

        var json = SettingsSerializer.Serialize(settings);
        var roundTripped = SettingsSerializer.Deserialize(json);

        Assert.Equal(ColorSchemeMode.Dark, roundTripped.ColorScheme);
    }
}
