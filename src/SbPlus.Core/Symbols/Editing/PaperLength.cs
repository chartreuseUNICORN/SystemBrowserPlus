namespace SbPlus.Core.Symbols.Editing;

/// <summary>Lengths of a symbol as they are on paper, in inches or millimeters.</summary>
public static class PaperLength
{
    public const double UnitsPerInch = 96;

    /// <summary>
    /// Such as <c>1 3/16"</c> or <c>30 mm</c>. Inches are fractions down to 1/64, or decimals when the length is not one.
    /// </summary>
    public static string Format(double units, bool metric) => throw new NotImplementedException();

    /// <summary>
    /// Reads 3/4, 1 3/16, 1-3/16", 0.75 in, 19, 19 mm or 1.9 cm; without a unit it is in inches, or in millimeters when
    /// <paramref name="metric"/>. Takes the decimal sign of the user and a dot.
    /// </summary>
    public static bool TryParse(string text, bool metric, out double units) => throw new NotImplementedException();

    /// <summary>Distance between grid points: 1/32 inch or 1 mm.</summary>
    public static double GridStep(bool metric) => throw new NotImplementedException();
}
