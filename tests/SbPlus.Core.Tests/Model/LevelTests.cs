using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class LevelTests
{
    private static SystemGraphBuilder NewBuilder() =>
        new SystemGraphBuilder().SetSystemType("CHWS", Discipline.Piping);

    private static LevelInfo Level(long id, string name, double elevation) =>
        new() { ElementId = id, Name = name, Elevation = elevation };

    [Fact]
    public void GraphHasNoLevelsByDefault()
    {
        Assert.Empty(NewBuilder().Build().Levels);
    }

    [Fact]
    public void LevelsAreSortedAscendingByElevation()
    {
        var graph = NewBuilder()
            .AddLevel(Level(30, "Roof", 26.0))
            .AddLevel(Level(10, "Level 1", 0.0))
            .AddLevel(Level(20, "Level 2", 13.0))
            .AddLevel(Level(5, "Basement", -10.5))
            .Build();

        Assert.Equal(
            new[] { "Basement", "Level 1", "Level 2", "Roof" },
            graph.Levels.Select(l => l.Name));
        Assert.Equal(
            new[] { -10.5, 0.0, 13.0, 26.0 },
            graph.Levels.Select(l => l.Elevation));
    }

    [Fact]
    public void LevelsWithEqualElevationAreOrderedByElementIdSoOutputIsStable()
    {
        var graph = NewBuilder()
            .AddLevel(Level(77, "T.O. Slab", 13.0))
            .AddLevel(Level(20, "Level 2", 13.0))
            .Build();

        Assert.Equal(new long[] { 20, 77 }, graph.Levels.Select(l => l.ElementId));
    }

    [Fact]
    public void AddingTheSameLevelTwiceKeepsOneEntry()
    {
        var graph = NewBuilder()
            .AddLevel(Level(10, "Level 1", 0.0))
            .AddLevel(Level(10, "Level 1", 0.0))
            .Build();

        var level = Assert.Single(graph.Levels);
        Assert.Equal(10, level.ElementId);
    }

    [Theory]
    [InlineData("LevelId")]
    [InlineData("ReferenceLevel")]
    [InlineData("FamilyLevelParam")]
    [InlineData("ReferenceLevelParam")]
    [InlineData("ScheduleLevelParam")]
    [InlineData("ScheduleOnlyLevelParam")]
    [InlineData("Host")]
    [InlineData("Geometry")]
    public void LevelSourceConstantsMatchTheirWireSpelling(string source)
    {
        var constants = typeof(LevelSources)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.Contains(source, constants);
    }
}
