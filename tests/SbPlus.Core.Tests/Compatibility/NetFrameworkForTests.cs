#if NETFRAMEWORK
namespace SbPlus.Core.Tests;

/// <summary>Members of .NET 8 that only the tests use, so that the tests are written once.</summary>
internal static class NetFrameworkForTests
{
    extension(StringSplitOptions)
    {
        /// <summary>The value .NET 8 gives it. <see cref="Split(string, char, StringSplitOptions)"/> acts on it.</summary>
        public static StringSplitOptions TrimEntries => (StringSplitOptions)2;
    }

    extension(Directory)
    {
        public static DirectoryInfo CreateTempSubdirectory(string prefix) =>
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));
    }

    public static string[] Split(this string text, char separator, StringSplitOptions options)
    {
        var trim = (options & (StringSplitOptions)2) != 0;
        var parts = text.Split([separator]).Select(p => trim ? p.Trim() : p);
        return (options & StringSplitOptions.RemoveEmptyEntries) != 0 ? [.. parts.Where(p => p.Length > 0)] : [.. parts];
    }

    public static string[] Split(this string text, string separator) => text.Split([separator], StringSplitOptions.None);

    public static bool StartsWith(this string text, char value) => text.Length > 0 && text[0] == value;
}
#endif
