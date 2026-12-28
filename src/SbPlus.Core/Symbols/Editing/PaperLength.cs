using System.Globalization;
using System.Text.RegularExpressions;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>Lengths of a symbol as they are on paper, in inches or millimeters.</summary>
public static class PaperLength
{
    public const double UnitsPerInch = 96;
    private const double UnitsPerMillimeter = UnitsPerInch / 25.4;

    /// <summary>
    /// Such as <c>1 3/16"</c> or <c>30 mm</c>. Inches are fractions down to 1/64, or decimals when the length is not one.
    /// </summary>
    public static string Format(double units, bool metric)
    {
        if (metric) return Decimal(units / UnitsPerMillimeter, 2) + " mm";

        var parts = Math.Round(Math.Abs(units) / UnitsPerInch * 64);
        // Within what a symbol file rounds away.
        if (Math.Abs(Math.Abs(units) - parts * UnitsPerInch / 64) > 0.001 || parts > 1e9) return Decimal(units / UnitsPerInch, 3) + "\"";

        long whole = (long)parts / 64, over = (long)parts % 64, under = 64;
        while (over > 0 && over % 2 == 0) (over, under) = (over / 2, under / 2);
        var text = over == 0 ? $"{whole}" : whole == 0 ? $"{over}/{under}" : $"{whole} {over}/{under}";
        return (units < 0 && parts > 0 ? "-" : "") + text + "\"";
    }

    /// <summary>In the user's language, without a minus sign alone.</summary>
    private static string Decimal(double value, int digits) =>
        NumberText.Format($"{Math.Round(value, digits, MidpointRounding.AwayFromZero) + 0.0}", CultureInfo.CurrentCulture);

    /// <summary>
    /// Reads 3/4, 1 3/16, 1-3/16", 0.75 in, 19, 19 mm or 1.9 cm; without a unit it is in inches, or in millimeters when
    /// <paramref name="metric"/>. Takes the decimal sign of the user and a dot.
    /// </summary>
    public static bool TryParse(string text, bool metric, out double units)
    {
        units = 0;
        if (text is null) return false;
        var match = Length.Match(text.Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, "."));
        if (!match.Success) return false;

        if (Number("whole") is not { } whole || Number("decimal") is not { } value
            || Number("over") is not { } over || Number("under") is not { } under) return false;
        value += whole;
        if (match.Groups["under"].Success)
        {
            if (under == 0) return false;
            value += over / under;
        }

        var scale = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "mm" => UnitsPerMillimeter,
            "cm" => 10 * UnitsPerMillimeter,
            "" => metric ? UnitsPerMillimeter : UnitsPerInch,
            _ => UnitsPerInch,
        };
        var result = value * scale * (match.Groups["minus"].Success ? -1 : 1);
        if (!double.IsFinite(result)) return false;
        units = result;
        return true;

        // 0 for a part that is not there, null for more digits than a number can have, which .NET Framework does not read.
        double? Number(string group) => match.Groups[group] is not { Success: true } g ? 0
            : double.TryParse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
    }

    private static readonly Regex Length = new(
        """
        ^\s*(?<minus>-)?\s*
        (?:(?:(?<whole>[0-9]+)(?:\s+|\s*-\s*))?(?<over>[0-9]+)\s*/\s*(?<under>[0-9]+)|(?<decimal>[0-9]+\.?[0-9]*|\.[0-9]+))
        \s*(?<unit>"|''|″|”|mm|cm|in\.?|inch|inches)?\s*$
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Distance between grid points: 1/32 inch or 1 mm.</summary>
    public static double GridStep(bool metric) => metric ? UnitsPerMillimeter : UnitsPerInch / 32;
}
