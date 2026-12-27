using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace SbPlus.Core.Compatibility;

/// <summary>
/// Reads a JSON number as .NET 8 does: as the nearest double, halves to even. .NET Framework can be one off in the
/// last digit, refuses 5E-324, and refuses a number that is too large, which .NET 8 reads as infinity.
/// An exact tie written with a long tail, such as 9007199254740993.0000, goes to even here and up on .NET 8.
/// </summary>
internal static class Net8NumberReader
{
    private const int FractionBits = 52;
    private const int LowestPower = -1074;
    private const int HighestPower = 971;
    private const long Infinity = 0x7FF0000000000000;

    public static double Read(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.Number) return reader.GetDouble(); // Gives the usual exception.
        var bytes = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray();
        return Parse(Encoding.UTF8.GetString(bytes));
    }

    /// <param name="number">A number in the grammar of JSON.</param>
    private static double Parse(string number)
    {
        var negative = number[0] == '-';
        var parts = number.TrimStart('-').Split('e', 'E');
        var point = parts[0].IndexOf('.');
        var decimals = point < 0 ? 0 : parts[0].Length - point - 1;
        var digits = parts[0].Replace(".", "").TrimStart('0');
        var exponent = parts.Length < 2 ? BigInteger.Zero : BigInteger.Parse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        exponent -= decimals;

        // The value is below 10^size, and at least a tenth of that.
        var size = exponent + digits.Length;
        var bits = digits.Length == 0 || size < -323 ? 0
            : size > 309 ? Infinity
            : Nearest(BigInteger.Parse(digits, CultureInfo.InvariantCulture), (int)exponent);
        return BitConverter.Int64BitsToDouble(negative ? bits | long.MinValue : bits);
    }

    /// <summary>The bits of the double nearest to digits * 10^exponent.</summary>
    private static long Nearest(BigInteger digits, int exponent)
    {
        var over = exponent > 0 ? digits * BigInteger.Pow(10, exponent) : digits;
        var under = exponent < 0 ? BigInteger.Pow(10, -exponent) : BigInteger.One;

        // Finds the power of two that leaves 53 bits before the point, or fewer for the smallest numbers.
        var power = Math.Max(BitLength(over) - BitLength(under) - FractionBits - 1, LowestPower);
        BigInteger mantissa, rest, whole;
        while (true)
        {
            whole = power > 0 ? under << power : under;
            mantissa = BigInteger.DivRem(power < 0 ? over << -power : over, whole, out rest);
            if (mantissa >> (FractionBits + 1) == 0) break;
            power++;
        }

        if (power > HighestPower) return Infinity;

        var half = (rest * 2).CompareTo(whole);
        if (half > 0 || half == 0 && !mantissa.IsEven) mantissa += 1;

        // The top bit of the mantissa is not stored. Adding it to the exponent also covers the carry of the rounding.
        return ((long)(power - LowestPower) << FractionBits) + (long)mantissa;
    }

    private static int BitLength(BigInteger value)
    {
        var bytes = value.ToByteArray();
        var length = 8 * bytes.Length;
        while (length > 0 && (bytes[(length - 1) / 8] >> ((length - 1) % 8) & 1) == 0) length--;
        return length;
    }
}
