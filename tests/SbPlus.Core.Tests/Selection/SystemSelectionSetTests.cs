using SbPlus.Core.Model;
using SbPlus.Core.Selection;
using Xunit;

namespace SbPlus.Core.Tests.Selection;

public class SystemSelectionSetTests
{
    private static SystemInfo Sys(long id, string name, string type, Discipline discipline = Discipline.Piping) =>
        new(id, name, type, discipline);

    // Two hot-water systems on type "HW", one chilled on type "CHW", one electrical panel.
    private static List<SystemInfo> Catalogue() =>
    [
        Sys(1, "HWS 4", "HW"),
        Sys(2, "HWR 4", "HW"),
        Sys(3, "CHWS 1", "CHW"),
        Sys(4, "Panel A", "Branch Panel", Discipline.Electrical),
    ];

    [Fact]
    public void AvailableTypes_AreDistinctAndOrdered()
    {
        var set = new SystemSelectionSet(Catalogue());

        Assert.Equal(new[] { "Branch Panel", "CHW", "HW" }, set.AvailableTypes);
    }

    [Fact]
    public void Listed_NoFilter_IsEverythingOrderedByName()
    {
        var set = new SystemSelectionSet(Catalogue());

        Assert.Equal(new[] { "CHWS 1", "HWR 4", "HWS 4", "Panel A" }, set.Listed.Select(s => s.Name));
    }

    [Fact]
    public void Listed_WithFilter_MatchesTypeExactly()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "HW" };

        Assert.Equal(new[] { "HWR 4", "HWS 4" }, set.Listed.Select(s => s.Name));
    }

    [Fact]
    public void Listed_SameName_TiebreaksBySystemId()
    {
        var set = new SystemSelectionSet([Sys(9, "Dup", "HW"), Sys(2, "Dup", "HW")]);

        Assert.Equal(new long[] { 2, 9 }, set.Listed.Select(s => s.SystemId));
    }

    [Fact]
    public void NewSet_HasNothingChecked()
    {
        var set = new SystemSelectionSet(Catalogue());

        Assert.Empty(set.CheckedIds);
        Assert.Empty(set.CheckedSystems);
        Assert.Null(set.Discipline);
        Assert.Equal("No systems selected", set.Summary);
    }

    [Fact]
    public void Toggle_ChecksThenUnchecks()
    {
        var set = new SystemSelectionSet(Catalogue());

        var on = set.Toggle(1);
        Assert.True(on.Changed);
        Assert.True(on.NowChecked);
        Assert.False(on.ClearedOtherDiscipline);
        Assert.Null(on.PreviousDiscipline);
        Assert.True(set.IsChecked(1));
        Assert.Equal(Discipline.Piping, set.Discipline);

        var off = set.Toggle(1);
        Assert.True(off.Changed);
        Assert.False(off.NowChecked);
        Assert.Equal(Discipline.Piping, off.PreviousDiscipline);
        Assert.False(set.IsChecked(1));
        Assert.Null(set.Discipline);
    }

    [Fact]
    public void Toggle_UnknownId_IsNoOp()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);

        var result = set.Toggle(999);

        Assert.False(result.Changed);
        Assert.False(result.NowChecked);
        Assert.False(result.ClearedOtherDiscipline);
        Assert.Equal(new long[] { 1 }, set.CheckedIds.Order());
    }

    [Fact]
    public void Toggle_OtherDiscipline_ClearsSetFirst()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);
        set.Toggle(2);

        var result = set.Toggle(4); // Electrical panel

        Assert.True(result.Changed);
        Assert.True(result.NowChecked);
        Assert.True(result.ClearedOtherDiscipline);
        Assert.Equal(Discipline.Piping, result.PreviousDiscipline);
        Assert.Equal(new long[] { 4 }, set.CheckedIds.Order());
        Assert.Equal(Discipline.Electrical, set.Discipline);
    }

    [Fact]
    public void CheckedSystems_AreOrderedByNameRegardlessOfCheckOrder()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1); // HWS 4
        set.Toggle(3); // CHWS 1
        set.Toggle(2); // HWR 4

        Assert.Equal(new[] { "CHWS 1", "HWR 4", "HWS 4" }, set.CheckedSystems.Select(s => s.Name));
    }

    [Fact]
    public void ChecksPersistAcrossFilterChange()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "HW" };
        set.Toggle(1); // HWS 4, type HW

        set.TypeFilter = "CHW";
        set.Toggle(3); // CHWS 1, type CHW

        Assert.Equal(new long[] { 1, 3 }, set.CheckedIds.Order());
        Assert.Equal(new[] { "CHWS 1" }, set.Listed.Select(s => s.Name));
        Assert.Equal("CHWS 1 (+1 not listed)", set.Summary);
    }

    [Fact]
    public void Summary_ListsUpToThreeNames()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);
        set.Toggle(2);

        Assert.Equal("HWR 4, HWS 4", set.Summary);
    }

    [Fact]
    public void Summary_TruncatesBeyondThree()
    {
        var systems = Enumerable.Range(0, 5)
            .Select(i => Sys(i + 1, ((char)('A' + i)).ToString(), "HW"))
            .ToList();
        var set = new SystemSelectionSet(systems);
        set.CheckAllListed();

        Assert.Equal("A, B, C, +2 more", set.Summary);
    }

    [Fact]
    public void Summary_TruncatesAndReportsNotListed()
    {
        var systems = Enumerable.Range(0, 5)
            .Select(i => Sys(i + 1, ((char)('A' + i)).ToString(), "HW"))
            .Concat(Enumerable.Range(0, 4).Select(i => Sys(i + 10, "Z" + i, "CHW")))
            .ToList();
        var set = new SystemSelectionSet(systems);
        set.CheckAllListed();          // all 9, one discipline
        set.TypeFilter = "HW";         // hides the 4 CHW ones

        Assert.Equal("A, B, C, +2 more (+4 not listed)", set.Summary);
    }

    [Fact]
    public void Summary_NoCheckedSystemListed_FallsBackToCount()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);
        set.Toggle(2);
        set.TypeFilter = "CHW";

        Assert.Equal("2 systems selected", set.Summary);
    }

    [Fact]
    public void Summary_SingleCheckedSystemNotListed_UsesSingular()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);
        set.TypeFilter = "CHW";

        Assert.Equal("1 system selected", set.Summary);
    }

    [Fact]
    public void CheckAllListed_ChecksOnlyListedAndReturnsNewCount()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "HW" };

        Assert.Equal(2, set.CheckAllListed());
        Assert.Equal(new long[] { 1, 2 }, set.CheckedIds.Order());

        Assert.Equal(0, set.CheckAllListed()); // already checked
    }

    [Fact]
    public void CheckAllListed_SkipsOtherDisciplinesWhenSetHasOne()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1); // Piping

        var added = set.CheckAllListed(); // unfiltered: 3 piping + 1 electrical

        Assert.Equal(2, added); // HWR 4 and CHWS 1
        Assert.Equal(new long[] { 1, 2, 3 }, set.CheckedIds.Order());
        Assert.Equal(Discipline.Piping, set.Discipline);
    }

    [Fact]
    public void CheckAllListed_ClearsWhenNoListedSystemMatchesCurrentDiscipline()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1); // Piping
        set.TypeFilter = "Branch Panel";

        var added = set.CheckAllListed();

        Assert.Equal(1, added);
        Assert.Equal(new long[] { 4 }, set.CheckedIds.Order());
        Assert.Equal(Discipline.Electrical, set.Discipline);
    }

    [Fact]
    public void CheckAllListed_EmptyListing_ReturnsZero()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "Nope" };

        Assert.Equal(0, set.CheckAllListed());
        Assert.Empty(set.CheckedIds);
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var set = new SystemSelectionSet(Catalogue());
        set.Toggle(1);
        set.Toggle(2);

        set.Clear();

        Assert.Empty(set.CheckedIds);
        Assert.Null(set.Discipline);
        Assert.Equal("No systems selected", set.Summary);
    }

    [Fact]
    public void ReplaceSystems_DropsVanishedCheckedIdsAndKeepsFilter()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "HW" };
        set.Toggle(1);
        set.Toggle(2);

        set.ReplaceSystems([Sys(2, "HWR 4", "HW"), Sys(5, "HWS 9", "HW")]);

        Assert.Equal(new long[] { 2 }, set.CheckedIds.Order());
        Assert.Equal("HW", set.TypeFilter);
        Assert.Equal(new[] { "HWR 4", "HWS 9" }, set.Listed.Select(s => s.Name));
    }

    [Fact]
    public void ReplaceSystems_ResetsFilterWhenTypeIsGone()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "CHW" };
        set.Toggle(3);

        set.ReplaceSystems([Sys(1, "HWS 4", "HW")]);

        Assert.Null(set.TypeFilter);
        Assert.Empty(set.CheckedIds);
        Assert.Equal(new[] { "HWS 4" }, set.Listed.Select(s => s.Name));
    }

    [Fact]
    public void CheckOnly_ReplacesTheSetAndMovesAFilterThatHidesIt()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "CHW" };
        set.Toggle(3);

        Assert.Equal(2, set.CheckOnly([1, 2, 2, 999]));

        Assert.Equal(new long[] { 1, 2 }, set.CheckedIds.Order());
        Assert.Equal("HW", set.TypeFilter);
    }

    [Fact]
    public void CheckOnly_KeepsAFilterThatListsOneOfThem()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "CHW" };

        set.CheckOnly([1, 3]);

        Assert.Equal("CHW", set.TypeFilter);
    }

    [Fact]
    public void CheckOnly_HoldsOneDiscipline()
    {
        var set = new SystemSelectionSet(Catalogue());

        Assert.Equal(1, set.CheckOnly([4, 1]));
        Assert.Equal(Discipline.Electrical, set.Discipline);
    }

    [Fact]
    public void CheckOnly_UnknownIds_LeaveTheSetAlone()
    {
        var set = new SystemSelectionSet(Catalogue()) { TypeFilter = "HW" };
        set.Toggle(1);

        Assert.Equal(0, set.CheckOnly([999]));

        Assert.True(set.IsChecked(1));
        Assert.Equal("HW", set.TypeFilter);
    }
}
