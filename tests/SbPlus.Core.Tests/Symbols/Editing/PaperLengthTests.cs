using System.Globalization;
using SbPlus.Core.Symbols.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Symbols.Editing;

public class PaperLengthTests
{
    [Theory]
    [InlineData(114, false, "1 3/16\"")]
    [InlineData(72, false, "3/4\"")]
    [InlineData(1.5, false, "1/64\"")]
    [InlineData(96, false, "1\"")]
    [InlineData(0, false, "0\"")]
    [InlineData(-72, false, "-3/4\"")]
    [InlineData(10, false, "0.104\"")]
    [InlineData(48.0004, false, "1/2\"")]
    [InlineData(113.38582677, true, "30 mm")]
    [InlineData(10, true, "2.65 mm")]
    [InlineData(-0.001, true, "0 mm")]
    public void Lengths_AreWrittenAsOnADrawing(double units, bool metric, string text) => InCulture("en-US", () =>
        Assert.Equal(text, PaperLength.Format(units, metric)));

    [Theory]
    [InlineData("3/4", false, 72)]
    [InlineData("1 3/16", false, 114)]
    [InlineData("1-3/16\"", false, 114)]
    [InlineData(" 1 - 3/16 in ", false, 114)]
    [InlineData("0.75 in", false, 72)]
    [InlineData(".75", false, 72)]
    [InlineData("2.", false, 192)]
    [InlineData("2 inches", true, 192)]
    [InlineData("25.4", true, 96)]
    [InlineData("25.4 mm", false, 96)]
    [InlineData("2.54CM", false, 96)]
    [InlineData("19", false, 19 * 96)]
    [InlineData("-1/2", false, -48)]
    public void WhatPeopleType_IsRead(string text, bool metric, double units)
    {
        foreach (var culture in new[] { "en-US", "de-DE" })
        {
            InCulture(culture, () =>
            {
                Assert.True(PaperLength.TryParse(text, metric, out var read));
                Assert.Equal(units, read, 9);
            });
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("in")]
    [InlineData("1/0")]
    [InlineData("1 2")]
    [InlineData("1,5")]
    [InlineData("1.2.3")]
    [InlineData("3 ft")]
    [InlineData("1e5")]
    [InlineData("--1")]
    [InlineData(null)]
    public void WhatIsNoLength_IsNotRead(string? text) => InCulture("en-US", () =>
        Assert.False(PaperLength.TryParse(text!, false, out _)));

    [Fact]
    public void ANumberThatIsTooLong_IsNotRead()
    {
        var digits = new string('9', 400);
        foreach (var text in new[] { digits, digits + "/2", "1/" + digits, "1 1/" + digits, digits + "." + digits })
            Assert.False(PaperLength.TryParse(text, false, out _), text.Substring(0, 5));
    }

    [Fact]
    public void TheDecimalSignOfTheUser_IsTakenAndWritten() => InCulture("de-DE", () =>
    {
        Assert.True(PaperLength.TryParse("2,54 cm", false, out var units));
        Assert.Equal(96, units, 9);
        Assert.Equal("2,65 mm", PaperLength.Format(10, true));
    });

    [Fact]
    public void WhatIsWritten_CanBeReadBack() => InCulture("fr-FR", () =>
    {
        for (var units = 0.0; units < 300; units += 0.37)
        {
            foreach (var metric in new[] { true, false })
            {
                Assert.True(PaperLength.TryParse(PaperLength.Format(units, metric), metric, out var read));
                Assert.Equal(units, read, tolerance: 0.05);
            }
        }
    });

    [Fact]
    public void TheGrid_IsOneThirtySecondOrAMillimeter() =>
        Assert.Equal((3, 96 / 25.4), (PaperLength.GridStep(false), PaperLength.GridStep(true)));

    private static void InCulture(string name, Action test)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(name);
            test();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
