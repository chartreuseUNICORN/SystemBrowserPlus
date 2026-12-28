using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>
/// The symbol file format, documented for users in <c>docs/symbol-files.md</c>. Coordinates are
/// centred on the symbol with Y down. A connection point is given as a side and a distance
/// along it, so it is always on the symbol's edge, where a line can reach it.
/// </summary>
public static class SymbolFile
{
    private const double MaxSize = 2000;

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        // A misspelt field must be reported, not silently ignored.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    }.WithSameNumbers();

    private sealed record FileDto
    {
        public double Width { get; init; }
        public double Height { get; init; }
        public bool? Rotate { get; init; }
        public bool UsesLineColor { get; init; }
        public bool HideLabel { get; init; }
        public string? OutlineColor { get; init; }
        public string? FillColor { get; init; }
        public string? Outline { get; init; }
        public List<PathDto>? Paths { get; init; }
        public List<ImageDto>? Images { get; init; }
        public List<PortDto>? Ports { get; init; }
        public List<TextDto>? Texts { get; init; }
        public Dictionary<string, double[]>? Anchors { get; init; }
    }

    private sealed record PathDto(string? Data, GlyphFill Fill);

    /// <param name="File">A file beside the symbol file; ignored when <paramref name="TypeImage"/> is set.</param>
    private sealed record ImageDto(
        string? File, bool TypeImage, double Width, double Height, double X, double Y, bool Recolor = false);

    private sealed record PortDto(
        string? Name, Side? Side, double At, PortFlow Flow, bool? Wide, double? X = null, double? Y = null, string? System = null);

    private sealed record TextDto(string? Text, double X, double Y, double Size);

    /// <summary>Reads a symbol file.</summary>
    /// <param name="folder">Where the picture files it names are.</param>
    /// <exception cref="FormatException">The file is valid JSON but not a usable symbol.</exception>
    /// <exception cref="JsonException">The file is not valid JSON, or has an unknown field.</exception>
    public static SymbolGlyph Parse(string json, string folder)
    {
        var dto = JsonSerializer.Deserialize<FileDto>(json, Options) ?? throw new FormatException("the file is empty");
        Require(dto.Width is > 0 and <= MaxSize && dto.Height is > 0 and <= MaxSize,
            $"width and height must be between 0 and {MaxSize}");
        Require(dto.Paths is { Count: > 0 } || dto.Images is { Count: > 0 } || dto.Texts is { Count: > 0 },
            "the symbol needs at least one path, image or text");
        RequireEntries(dto.Paths, "paths");
        RequireEntries(dto.Images, "images");
        RequireEntries(dto.Ports, "ports");
        RequireEntries(dto.Texts, "texts");

        var ports = (dto.Ports ?? []).Select((p, i) => Port(p, i, dto)).ToList();
        var duplicate = ports.Where(p => p.Name is not null)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        Require(duplicate is null, $"two ports are named \"{duplicate?.Key}\"");

        return new SymbolGlyph
        {
            Width = dto.Width,
            Height = dto.Height,
            CanRotate = dto.Rotate ?? true,
            IsLine = dto.UsesLineColor,
            HideDefaultLabel = dto.HideLabel,
            OneLinePerPort = true,
            Outline = dto.Outline is null ? null : CheckPath(dto.Outline),
            OutlineColor = CheckColor(dto.OutlineColor),
            FillColor = CheckColor(dto.FillColor),
            Ports = ports,
            Paths = (dto.Paths ?? []).Select(p => new GlyphPath(CheckPath(p.Data), p.Fill)).ToList(),
            Images = (dto.Images ?? []).Select(i => Image(i, folder, dto)).ToList(),
            Texts = (dto.Texts ?? []).Select(t => new GlyphText(
                t.Text ?? throw new FormatException("a text needs \"text\""), t.X, t.Y, t.Size > 0 ? t.Size : 10)).ToList(),
            Anchors = (dto.Anchors ?? []).ToDictionary(a => a.Key, a =>
            {
                Require(a.Value is { Length: 2 }, $"anchor \"{a.Key}\" must be [x, y]");
                return (a.Value[0], a.Value[1]);
            }),
        };
    }

    /// <summary>Writes a glyph as a symbol file, so a built-in symbol can be the starting point for a new one.</summary>
    public static string Write(SymbolGlyph glyph)
    {
        ArgumentNullException.ThrowIfNull(glyph);
        return JsonSerializer.Serialize(new FileDto
        {
            Width = glyph.Width,
            Height = glyph.Height,
            Rotate = glyph.CanRotate ? null : false,
            UsesLineColor = glyph.IsLine,
            HideLabel = glyph.HideDefaultLabel,
            OutlineColor = glyph.OutlineColor,
            FillColor = glyph.FillColor,
            Outline = glyph.Outline,
            Paths = glyph.Paths.Select(p => new PathDto(
                p.X == 0 && p.Y == 0 ? p.Data : PathScale.Apply(p.Data, 1, 1, p.X, p.Y), p.Fill)).ToList(),
            Images = glyph.Images.Count == 0 ? null : glyph.Images.Select(i =>
                new ImageDto(Path.GetFileName(i.File), i.File is null, i.Width, i.Height, i.X, i.Y, i.Recolor && i.File is not null)).ToList(),
            Ports = glyph.Ports.Select(p => ToDto(p, glyph)).ToList(),
            Texts = glyph.Texts.Count == 0 ? null : glyph.Texts.Select(t => new TextDto(t.Format, t.X, t.Y, t.Size)).ToList(),
            Anchors = glyph.Anchors.Count == 0 ? null : glyph.Anchors.ToDictionary(a => a.Key, a => new[] { a.Value.X, a.Value.Y }),
        }, Options);
    }

    private static PortDto ToDto(GlyphPort port, SymbolGlyph glyph)
    {
        var (ox, oy) = PortAssigner.Outward(port.Side);
        var upright = port.Side is Side.Left or Side.Right;
        var onEdge = Math.Abs(ox * port.X + oy * port.Y - (upright ? glyph.Width : glyph.Height) / 2) < 1e-6;
        return onEdge
            ? new PortDto(port.Name, port.Side, upright ? port.Y : port.X, port.Flow, port.Wide, System: port.System)
            : new PortDto(port.Name, port.Side, 0, port.Flow, port.Wide, port.X, port.Y, port.System);
    }

    private static string? CheckColor(string? color)
    {
        if (color is null) return null;
        Require(Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"), $"color \"{color}\" must look like #1A2B3C");
        return color;
    }

    private static GlyphPort Port(PortDto port, int index, FileDto symbol)
    {
        var name = port.Name ?? $"number {index + 1}";
        Require(port.Side is not null, $"port {name} needs a side: Left, Right, Top or Bottom");
        var side = port.Side!.Value;
        var upright = side is Side.Left or Side.Right;
        var half = (upright ? symbol.Height : symbol.Width) / 2;
        if (port.X is not null || port.Y is not null)
        {
            double x = port.X ?? 0, y = port.Y ?? 0;
            Require(port.At == 0, $"port {name} has both \"at\" and \"x\" or \"y\"; use one of them");
            Require(Math.Abs(x) <= symbol.Width / 2 && Math.Abs(y) <= symbol.Height / 2, $"port {name} is off the symbol");
            return new GlyphPort(x, y, side, port.Flow, port.Name, port.Wide, port.System);
        }

        Require(Math.Abs(port.At) <= half, $"port {name} is off the symbol: \"at\" must be between -{half} and {half}");

        var (ox, oy) = PortAssigner.Outward(side);
        return upright
            ? new GlyphPort(ox * symbol.Width / 2, port.At, side, port.Flow, port.Name, port.Wide, port.System)
            : new GlyphPort(port.At, oy * symbol.Height / 2, side, port.Flow, port.Name, port.Wide, port.System);
    }

    private static GlyphImage Image(ImageDto image, string folder, FileDto symbol)
    {
        double width = image.Width > 0 ? image.Width : symbol.Width, height = image.Height > 0 ? image.Height : symbol.Height;
        // Both are opaque as a rule, and a stencil without transparency is a solid block.
        Require(!image.Recolor || !image.TypeImage && image.File?.EndsWith(".png", StringComparison.OrdinalIgnoreCase) != false,
            "\"recolor\" only works with a PNG \"file\" that has a transparent background");
        if (image.TypeImage) return new GlyphImage(null, width, height, image.X, image.Y);

        Require(!string.IsNullOrWhiteSpace(image.File), "an image needs \"file\" or \"typeImage\": true");
        // Symbol folders are shared, so a file may only name a picture that sits beside it.
        Require(image.File!.IndexOfAny(['/', '\\', ':']) < 0, $"image \"{image.File}\" must be a file name without a folder");
        Require(new[] { ".png", ".jpg", ".jpeg" }.Any(e => image.File.EndsWith(e, StringComparison.OrdinalIgnoreCase)),
            $"image \"{image.File}\" must be a PNG or JPEG");
        // On .NET Framework, Path.Combine throws for a character that no path can have.
        Require((folder + image.File).IndexOfAny(Path.GetInvalidPathChars()) < 0 && File.Exists(Path.Combine(folder, image.File)),
            $"image \"{image.File}\" is not in the symbol folder");
        return new GlyphImage(Path.Combine(folder, image.File), width, height, image.X, image.Y, image.Recolor);
    }

    /// <summary>
    /// Checks path data against the subset SVG and WPF share, and rewrites it with single
    /// spaces so that both read it the same way.
    /// </summary>
    private static string CheckPath(string? data)
    {
        Require(!string.IsNullOrWhiteSpace(data), "a path needs \"data\"");
        var tokens = PathToken.Matches(data!).Select(m => m.Value).ToList();
        Require(PathToken.Replace(data!, "").All(c => char.IsWhiteSpace(c) || c == ','),
            $"path \"{data}\" may only use the commands M, L, A and Z in capitals, and numbers");
        Require(tokens.Count > 0 && tokens[0] == "M", $"path \"{data}\" must start with M");

        for (var i = 0; i < tokens.Count;)
        {
            var command = tokens[i++];
            var count = command switch { "M" or "L" => 2, "A" => 7, "Z" => 0, _ => -1 };
            Require(count >= 0, $"path \"{data}\": repeat the command letter before every point");
            Require(i + count <= tokens.Count && tokens.Skip(i).Take(count).All(IsNumber),
                $"path \"{data}\": {command} needs {count} numbers");
            if (command == "A")
                Require(tokens[i + 3] is "0" or "1" && tokens[i + 4] is "0" or "1", $"path \"{data}\": the arc flags must be 0 or 1");
            i += count;
        }

        return string.Join(' ', tokens);
    }

    private static bool IsNumber(string token) =>
        double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static void RequireEntries<T>(List<T>? list, string name) where T : class =>
        Require(list?.Any(entry => entry is null) != true, $"\"{name}\" has an entry that is null");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new FormatException(message);
    }

    private static readonly Regex PathToken = new(@"[MLAZ]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?", RegexOptions.Compiled);
}
