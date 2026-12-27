using System.Globalization;
using System.Text.Json;
#if NETFRAMEWORK
using SbPlus.Core.Compatibility;
#endif

namespace SbPlus.Core.Serialization;

/// <summary>
/// Numbers as text, the same in Revit 2024 (.NET Framework) as in later years (.NET). Use it for text
/// that goes into a drawing, a file or a comparison: <c>ToString()</c> and
/// <see cref="FormattableString.Invariant"/> round to 15 digits on .NET Framework only.
/// </summary>
public static class NumberText
{
    /// <summary><c>value?.ToString()</c>, in the culture of the user.</summary>
    public static string? Of(object? value) =>
#if NETFRAMEWORK
        value switch
        {
            double d => Net8NumberFormatter.Shortest(d, CultureInfo.CurrentCulture),
            float f => Net8NumberFormatter.Shortest(f, CultureInfo.CurrentCulture),
            _ => value?.ToString(),
        };
#else
        value?.ToString();
#endif

    /// <summary><see cref="FormattableString.Invariant"/>.</summary>
    public static string Invariant(FormattableString text) => Format(text, CultureInfo.InvariantCulture);

    public static string Format(FormattableString text, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(text);
#if NETFRAMEWORK
        return text.ToString(new Net8NumberFormatter(culture));
#else
        return text.ToString(culture);
#endif
    }

    /// <summary>Makes a serializer read and write doubles the same on both targets.</summary>
    internal static JsonSerializerOptions WithSameNumbers(this JsonSerializerOptions options)
    {
#if NETFRAMEWORK
        options.Converters.Add(new Net8DoubleConverter());
#endif
        return options;
    }

    internal static double ReadDouble(ref Utf8JsonReader reader) =>
#if NETFRAMEWORK
        Net8NumberReader.Read(ref reader);
#else
        reader.GetDouble();
#endif

    internal static void WriteNumber(Utf8JsonWriter writer, double value)
    {
#if NETFRAMEWORK
        writer.WriteRawValue(Net8NumberFormatter.Shortest(value, CultureInfo.InvariantCulture));
#else
        writer.WriteNumberValue(value);
#endif
    }

    internal static void WriteNumber(Utf8JsonWriter writer, float value)
    {
#if NETFRAMEWORK
        writer.WriteRawValue(Net8NumberFormatter.Shortest(value, CultureInfo.InvariantCulture));
#else
        writer.WriteNumberValue(value);
#endif
    }
}
