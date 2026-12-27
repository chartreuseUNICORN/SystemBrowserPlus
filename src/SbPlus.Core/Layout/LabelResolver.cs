using System.Text.RegularExpressions;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Layout;

public static class LabelResolver
{
    private static readonly HashSet<string> KnownProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "ElementId", "Name", "Id", "Kind", "Category"
    };

    public static string Resolve(SysNode node, LabelDef label)
    {
        if (!label.Visible)
            return " ";

        var text = TryResolve(node, label.Format);
        if (text is null && label.FallbackFormat is not null)
            text = TryResolve(node, label.FallbackFormat);

        text ??= node.ElementId.ToString();
        text = text.Replace("\\n", "\n");

        if (label.MaxLength > 0 && text.Length > label.MaxLength)
            text = text[..(label.MaxLength - 1)] + "…";

        return text;
    }

    // Unknown property names and parameters absent from Metadata (never seen by
    // extraction or polling — likely a bad name in the format string) render as a
    // visible ⟨Name?⟩ marker instead of triggering the fallback. Parameters that
    // are present but empty (the data exists, just unset) keep the fallback path.
    private static string? TryResolve(SysNode node, string format)
    {
        bool anyEmpty = false;

        var result = PropertyPattern.Replace(format, match =>
        {
            var key = match.Groups[1].Value;
            if (!KnownProperties.Contains(key))
                return Marker(key);
            var value = ResolveProperty(node, key);
            if (string.IsNullOrEmpty(value))
            {
                anyEmpty = true;
                return "";
            }
            return value;
        });

        result = ParameterPattern.Replace(result, match =>
        {
            var key = match.Groups[1].Value;
            if (!node.Metadata.ContainsKey(key))
                return Marker(key);
            var value = NumberText.Of(node.Metadata[key]);
            if (string.IsNullOrEmpty(value))
            {
                anyEmpty = true;
                return "";
            }
            return value;
        });

        return anyEmpty ? null : result;
    }

    private static string Marker(string key) => $"⟨{key}?⟩";

    private static string? ResolveProperty(SysNode node, string key) => key.ToLowerInvariant() switch
    {
        "elementid" => node.ElementId.ToString(),
        "name" => node.Name,
        "id" => node.Id,
        "kind" => node.Kind.ToString(),
        "category" => node.Category,
        _ => null,
    };

    public static IReadOnlyList<string> ExtractParameterNames(string format)
    {
        return ParameterPattern.Matches(format)
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
    }

    public static IReadOnlyList<string> ValidateFormat(
        string format, IReadOnlyCollection<string>? availableParams = null)
    {
        var invalid = new List<string>();

        foreach (Match m in PropertyPattern.Matches(format))
        {
            if (!KnownProperties.Contains(m.Groups[1].Value))
                invalid.Add($"[{m.Groups[1].Value}]");
        }

        if (availableParams is not null)
        {
            foreach (Match m in ParameterPattern.Matches(format))
            {
                if (!availableParams.Contains(m.Groups[1].Value))
                    invalid.Add($"{{{m.Groups[1].Value}}}");
            }
        }

        return invalid;
    }

    private static readonly Regex PropertyPattern = new(@"\[(\w+)\]", RegexOptions.Compiled);

    private static readonly Regex ParameterPattern = new(@"\{([^}]+)\}", RegexOptions.Compiled);
}
