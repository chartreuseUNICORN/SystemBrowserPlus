using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SbPlus.Core.Compatibility;

/// <summary>
/// Writes numbers on .NET Framework as .NET 8 does. .NET Framework rounds a number without a format to
/// 15 digits, where .NET 8 writes the fewest digits that read back as the same number. For F2 and the like
/// .NET 8 rounds the exact value, and halves to even. .NET Framework also drops the sign of a negative number
/// that rounds to zero.
/// </summary>
internal sealed class Net8NumberFormatter(CultureInfo culture) : IFormatProvider, ICustomFormatter
{
    public object? GetFormat(Type? formatType) =>
        formatType == typeof(ICustomFormatter) ? this : culture.GetFormat(formatType);

    public string Format(string? format, object? arg, IFormatProvider? formatProvider) => arg switch
    {
        double d when string.IsNullOrEmpty(format) => Shortest(d, culture),
        float f when string.IsNullOrEmpty(format) => Shortest(f, culture),
        double d when format![0] == 'F' && Fixed(d, format) is { } text => WithSign(d, text),
        double d => WithSign(d, d.ToString(format, culture)),
        IFormattable formattable => formattable.ToString(format, culture),
        _ => arg?.ToString() ?? "",
    };

    public static string Shortest(double value, CultureInfo culture)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
            return WithSign(value, value.ToString(culture));

        var bits = BitConverter.DoubleToInt64Bits(value);
        return Shortest(value, bits & 0xFFFFFFFFFFFFF, (int)(bits >> 52 & 0x7FF), 52, 15, 17, culture);
    }

    public static string Shortest(float value, CultureInfo culture)
    {
        if (value == 0 || float.IsNaN(value) || float.IsInfinity(value))
            return WithSign(value, value.ToString(culture));

        var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        return Shortest(value, bits & 0x7FFFFF, bits >> 23 & 0xFF, 23, 6, 9, culture);
    }

    /// <summary>
    /// The fewest digits that are nearer to the value than to its neighbours. In whole numbers, because
    /// .NET Framework does not always read 16 or 17 digits back exactly.
    /// </summary>
    /// <param name="value">For its sign and size.</param>
    /// <param name="fraction">The stored bits of the mantissa.</param>
    /// <param name="exponent">The stored bits of the exponent. Zero for a number too small to have full precision.</param>
    /// <param name="width">The number of bits in <paramref name="fraction"/>.</param>
    /// <param name="safe">The number of digits that every number with full precision can hold.</param>
    /// <param name="most">The number of digits that is always enough, and where .NET 8 starts to write an exponent.</param>
    private static string Shortest(double value, long fraction, int exponent, int width, int safe, int most, CultureInfo culture)
    {
        var full = exponent > 0;
        var mantissa = full ? fraction | 1L << width : fraction;
        var bias = (1 << (width == 52 ? 10 : 7)) - 1;
        var power = Math.Max(exponent, 1) - bias - width - 2;

        // The value is number / divisor. The neighbours are 4 units away, or 2 below a power of two.
        var unit = power > 0 ? BigInteger.One << power : BigInteger.One;
        var number = mantissa * 4 * unit;
        var divisor = power < 0 ? BigInteger.One << -power : BigInteger.One;
        var below = full && fraction == 0 && exponent > 1 ? unit : 2 * unit;
        var above = 2 * unit;

        var first = (int)Math.Floor(Math.Log10(Math.Abs(value)));
        while (number * Power(-first - 1) >= divisor * Power(first + 1)) first++;
        while (number * Power(-first) < divisor * Power(first)) first--;

        for (var count = full ? safe : 1; ; count++)
        {
            var last = first - count + 1;
            var up = Power(-last);
            var step = divisor * Power(last);
            var digits = BigInteger.DivRem(number * up, step, out var rest);
            if (IsUp(rest, step, digits)) digits += 1;

            var off = digits * step - number * up;
            var reach = (off.Sign < 0 ? below : above) * up;
            var distance = BigInteger.Abs(off).CompareTo(reach);
            if (count < most && (distance > 0 || distance == 0 && mantissa % 2 != 0)) continue;

            var text = digits.ToString(CultureInfo.InvariantCulture);
            return Layout(value < 0, text.TrimEnd('0'), last + text.Length - 1, most, culture);
        }
    }

    /// <summary>Whether to round up. Halves go to even.</summary>
    private static bool IsUp(BigInteger rest, BigInteger whole, BigInteger digits)
    {
        var half = (rest * 2).CompareTo(whole);
        return half > 0 || half == 0 && !digits.IsEven;
    }

    /// <summary>10 to the power, or 1 when it is negative.</summary>
    private static BigInteger Power(int exponent) => exponent > 0 ? BigInteger.Pow(10, exponent) : BigInteger.One;

    /// <summary>Null when it is better left to .NET Framework.</summary>
    private string? Fixed(double value, string format)
    {
        if (!int.TryParse(format.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var decimals)
            || decimals > 20 || double.IsNaN(value) || double.IsInfinity(value)) return null;

        // The value is mantissa * 2^exponent.
        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)(bits >> 52 & 0x7FF);
        BigInteger mantissa = bits & 0xFFFFFFFFFFFFF | (exponent > 0 ? 1L << 52 : 0);
        exponent = Math.Max(exponent, 1) - 1075;

        var scaled = mantissa * BigInteger.Pow(10, decimals);
        if (exponent >= 0)
        {
            scaled <<= exponent;
        }
        else
        {
            var one = BigInteger.One << -exponent;
            scaled = BigInteger.DivRem(scaled, one, out var rest);
            if (IsUp(rest, one, scaled)) scaled += 1;
        }

        var digits = scaled.ToString(CultureInfo.InvariantCulture).PadLeft(decimals + 1, '0');
        var sign = value < 0 && !scaled.IsZero ? culture.NumberFormat.NegativeSign : "";
        return sign + digits.Substring(0, digits.Length - decimals)
            + (decimals > 0 ? culture.NumberFormat.NumberDecimalSeparator + digits.Substring(digits.Length - decimals) : "");
    }

    /// <summary>Puts the point where .NET 8 does: an exponent is written below 0.0001 and from 1E+<paramref name="limit"/>.</summary>
    private static string Layout(bool negative, string digits, int exponent, int limit, CultureInfo culture)
    {
        var numbers = culture.NumberFormat;
        var sign = negative ? numbers.NegativeSign : "";

        string Point(string whole, string rest) =>
            sign + whole + (rest.Length > 0 ? numbers.NumberDecimalSeparator + rest : "");

        if (exponent < -4 || exponent >= limit)
        {
            return Point(digits.Substring(0, 1), digits.Substring(1))
                + "E" + (exponent < 0 ? numbers.NegativeSign : numbers.PositiveSign)
                + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
        }

        if (exponent < 0) return Point("0", new string('0', -exponent - 1) + digits);
        digits = digits.PadRight(exponent + 1, '0');
        return Point(digits.Substring(0, exponent + 1), digits.Substring(exponent + 1));
    }

    private static string WithSign(double value, string text) =>
        IsNegative(value) && text.All(c => c is '0' or '.' or ',') ? "-" + text : text;

    private static bool IsNegative(double value) => BitConverter.DoubleToInt64Bits(value) < 0 && !double.IsNaN(value);
}

/// <summary>
/// System.Text.Json writes 17 digits on .NET Framework, so 0.1 as 0.10000000000000001, and does not always read
/// the number back that was written.
/// </summary>
internal sealed class Net8DoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Net8NumberReader.Read(ref reader);

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        writer.WriteRawValue(Net8NumberFormatter.Shortest(value, CultureInfo.InvariantCulture));
}
