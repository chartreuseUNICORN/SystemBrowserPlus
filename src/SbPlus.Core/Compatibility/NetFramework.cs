using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Compatibility;

/// <summary>
/// Members of .NET 8 that .NET Framework lacks, with the same results, so that the rest of the code is
/// written once. Compiled for net48 only. The extension blocks need C# 14, so the .NET 10 SDK.
/// </summary>
internal static class NetFramework
{
    extension(ArgumentNullException)
    {
        public static void ThrowIfNull(
            [NotNull] object? argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument is null) throw new ArgumentNullException(paramName);
        }
    }

    extension(ArgumentOutOfRangeException)
    {
        public static void ThrowIfNegative(
            double value, [CallerArgumentExpression(nameof(value))] string? paramName = null)
        {
            // By the sign bit, so also -0 and NaN.
            if (BitConverter.DoubleToInt64Bits(value) < 0)
                throw new ArgumentOutOfRangeException(paramName, value, $"{paramName} must not be negative.");
        }
    }

    extension(Math)
    {
        public static double Clamp(double value, double min, double max)
        {
            if (min > max) throw new ArgumentException($"{min} is greater than {max}.");
            return value < min ? min : value > max ? max : value;
        }

        /// <summary>Exact for powers of two, as on .NET 8. <c>Math.Log(x, 2)</c> is not.</summary>
        public static double Log2(double value)
        {
            var log = Math.Log(value, 2);
            var whole = Math.Round(log);
            return Math.Pow(2, whole) == value ? whole : log;
        }
    }

    extension(double)
    {
        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    extension(byte)
    {
        public static bool TryParse(ReadOnlySpan<char> text, NumberStyles style, IFormatProvider? provider, out byte result) =>
            byte.TryParse(text.ToString(), style, provider, out result);
    }

    extension(Enum)
    {
        public static T[] GetValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));

        public static string[] GetNames<T>() where T : struct, Enum => Enum.GetNames(typeof(T));
    }

    extension(string)
    {
        public static string Join(char separator, IEnumerable<string> values) => string.Join(separator.ToString(), values);
    }

    public static bool Contains(this string text, string value, StringComparison comparison) =>
        text.IndexOf(value, comparison) >= 0;

    /// <summary>For interpolated strings, whose numbers it writes as .NET 8 does.</summary>
    public static StringBuilder Append(this StringBuilder builder, CultureInfo culture, FormattableString text) =>
        builder.Append(NumberText.Format(text, culture));

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }

    public static TValue? GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dictionary, TKey key) =>
        dictionary.TryGetValue(key, out var value) ? value : default;

    public static TValue GetValueOrDefault<TKey, TValue>(
        this IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue) =>
        dictionary.TryGetValue(key, out var value) ? value : defaultValue;

    public static bool TryAdd<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
    {
        if (dictionary.ContainsKey(key)) return false;
        dictionary.Add(key, value);
        return true;
    }

    public static bool TryDequeue<T>(this Queue<T> queue, [MaybeNullWhen(false)] out T result)
    {
        var any = queue.Count > 0;
        result = any ? queue.Dequeue() : default;
        return any;
    }

    public static bool TryPop<T>(this Stack<T> stack, [MaybeNullWhen(false)] out T result)
    {
        var any = stack.Count > 0;
        result = any ? stack.Pop() : default;
        return any;
    }

    public static IEnumerable<T> SkipLast<T>(this IEnumerable<T> source, int count)
    {
        var held = new Queue<T>();
        foreach (var item in source)
        {
            held.Enqueue(item);
            if (held.Count > count) yield return held.Dequeue();
        }
    }

    public static IOrderedEnumerable<T> Order<T>(this IEnumerable<T> source, IComparer<T>? comparer = null) =>
        source.OrderBy(item => item, comparer);

    public static IEnumerable<T> DistinctBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector)
    {
        var seen = new HashSet<TKey>();
        foreach (var item in source)
        {
            if (seen.Add(keySelector(item))) yield return item;
        }
    }

    public static T? MinBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector) =>
        Best(source, keySelector, (key, best) => Comparer<TKey>.Default.Compare(key, best) < 0);

    public static T? MaxBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> keySelector) =>
        Best(source, keySelector, (key, best) => Comparer<TKey>.Default.Compare(key, best) > 0);

    /// <summary>
    /// The first of equals. Null keys count only when there is no other. An empty sequence gives null, or an exception
    /// when T cannot be null.
    /// </summary>
    private static T? Best<T, TKey>(IEnumerable<T> source, Func<T, TKey> keySelector, Func<TKey, TKey, bool> better)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);

        using var items = source.GetEnumerator();
        if (!items.MoveNext())
            return default(T) is null ? default : throw new InvalidOperationException("Sequence contains no elements");

        var best = items.Current;
        var bestKey = keySelector(best);
        while (items.MoveNext())
        {
            var key = keySelector(items.Current);
            if (key is null || bestKey is not null && !better(key, bestKey)) continue;
            best = items.Current;
            bestKey = key;
        }

        return best;
    }

    /// <summary>A <see cref="MatchCollection"/> is not a sequence of <see cref="Match"/> on .NET Framework.</summary>
    public static IEnumerable<T> Select<T>(this MatchCollection matches, Func<Match, T> selector) =>
        matches.Cast<Match>().Select(selector);
}

internal sealed class ReferenceEqualityComparer : IEqualityComparer<object?>
{
    public static ReferenceEqualityComparer Instance { get; } = new();

    bool IEqualityComparer<object?>.Equals(object? x, object? y) => ReferenceEquals(x, y);

    int IEqualityComparer<object?>.GetHashCode(object? obj) => RuntimeHelpers.GetHashCode(obj!);
}
