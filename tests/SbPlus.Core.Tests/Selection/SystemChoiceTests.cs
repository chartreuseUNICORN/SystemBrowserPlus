using SbPlus.Core.Model;
using SbPlus.Core.Selection;
using Xunit;

namespace SbPlus.Core.Tests.Selection;

public class SystemChoiceTests
{
    private static readonly SystemMembership Supply = new(1, Discipline.Duct);
    private static readonly SystemMembership Return = new(2, Discipline.Duct);
    private static readonly SystemMembership Chilled = new(3, Discipline.Piping);
    private static readonly SystemMembership Panel = new(4, Discipline.Electrical);

    [Fact]
    public void NothingInASystem_IsNoChoice()
    {
        Assert.Null(SystemChoice.From([]));
        Assert.Null(SystemChoice.From([[], []]));
    }

    [Fact]
    public void SeveralElements_GiveEachSystemOnce()
    {
        var choice = SystemChoice.From([[Supply], [Supply], [Return], []])!;

        Assert.Equal(Discipline.Duct, choice.Discipline);
        Assert.Equal(new long[] { 1, 2 }, choice.SystemIds);
        Assert.Empty(choice.LeftOut);
    }

    [Fact]
    public void PipeWithAirHandler_ShowsPiping()
    {
        var choice = SystemChoice.From([[Supply, Return, Chilled, Panel], [Chilled]])!;

        Assert.Equal(Discipline.Piping, choice.Discipline);
        Assert.Equal(new long[] { 3 }, choice.SystemIds);
        Assert.Equal(new[] { Discipline.Duct, Discipline.Electrical }, choice.LeftOut);
    }

    [Fact]
    public void AirHandlerAlone_ShowsDucts_WhateverTheOrder()
    {
        var choice = SystemChoice.From([[Panel, Chilled, Return, Supply]])!;

        Assert.Equal(Discipline.Duct, choice.Discipline);
        Assert.Equal(new[] { Discipline.Piping, Discipline.Electrical }, choice.LeftOut);
    }
}
