using System.Globalization;
using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>
/// The inside of one electrical board: its main, its bus and one way per circuit. The number of ways
/// follows from what the board feeds, and their spacing from where that ends up in the drawing, so
/// the symbol is drawn again once the layout has placed it. The devices are symbols from the catalog,
/// so a symbol file can replace any of them.
/// </summary>
internal sealed class Switchboard
{
    /// <summary>Start of the names of the connection points for incoming lines: "feed.1", "feed.2".</summary>
    public const string FeedPrefix = "feed.";

    private const double Pad = 8;
    private const double Lead = 9;
    private const double TextGap = 4;
    private const double TextSize = 9;
    private const double BusHeight = 3;
    private const double FeedSpacing = 18;
    private const double Dash = 5;

    /// <summary>Where a breaker could go: both ends of a gap in the line.</summary>
    private static readonly SymbolGlyph OpenWay = new()
    {
        Width = 18, Height = 6, Ports = [new(-9, 0, Side.Left), new(9, 0, Side.Right)],
        Paths = [new("M -9 -1.5 L -6 -1.5 L -6 1.5 L -9 1.5 Z M 6 -1.5 L 9 -1.5 L 9 1.5 L 6 1.5 Z", GlyphFill.Solid)],
    };

    private readonly record struct Device(SymbolGlyph Glyph, string Text);

    /// <summary>What sits on each way; null for a line that goes straight through, which has no known protection.</summary>
    private readonly Dictionary<string, Device?> _ways;
    private readonly Device? _main;
    private readonly int _feeds;
    private readonly BoardOutline _outline;

    // Until the engine measures the texts for real, a guess is good enough to have a symbol at all.
    private MeasureLabel _measure = (text, size) => (0.6 * size * text.Length, 1.2 * size);
    private (double Width, double Height) _label;

    private Switchboard(Dictionary<string, Device?> ways, Device? main, int feeds, BoardOutline outline) =>
        (_ways, _main, _feeds, _outline) = (ways, main, feeds, outline);

    /// <summary>
    /// The board drawn for a node, or null when nothing is known about its inside, such as a panel on
    /// a data system or one that feeds nothing on the drawing and has no main.
    /// </summary>
    public static Switchboard? For(SystemGraph graph, SysNode node, OneLineSettings settings, SymbolCatalog catalog)
    {
        var breaker = Upright(catalog.Get(settings.Breaker) ?? catalog.Get(nameof(SymbolKind.CircuitBreaker))!);
        var lugs = Upright(catalog.Get(nameof(SymbolKind.Lugs))!);

        var ways = new Dictionary<string, Device?>();
        foreach (var edge in graph.Edges.Where(e => e.SourceId == node.Id && e.TargetId != node.Id))
            ways[KeyOf(edge)] = OneLineView.IsPowerWay(edge) ? DeviceOn(edge) : null;

        var main = Main();
        if (main is null && ways.Values.All(w => w is null)) return null;
        return new Switchboard(ways, main, graph.Edges.Count(e => e.TargetId == node.Id && e.SourceId != node.Id), settings.Outline);

        Device DeviceOn(SysEdge edge)
        {
            // A summary stands for several ways; the count takes the place of the rating.
            if (edge.Metadata.GetValueOrDefault(OneLineView.BreakerCountKey) is int count)
                return count == 0 ? new Device(Upright(OpenWay), "") : new Device(breaker, NumberText.Invariant($"({count})"));
            if (Text(edge.Metadata, OneLineView.CircuitKindKey) == nameof(CircuitKind.Space)) return new Device(Upright(OpenWay), "");
            if (Text(edge.Metadata, "ConnectionType") == "FeedThruLugs") return new Device(lugs, "");
            return new Device(breaker, Rating(edge, settings.BreakerLabel));
        }

        Device? Main()
        {
            // Free text in Revit, by convention MCB or MLO. The breaker rating may be left over from before.
            var type = Text(node.Metadata, "MainsType") ?? "";
            var rating = Text(node.Metadata, "MainBreakerRating") ?? "";
            if (type.Contains("MLO", StringComparison.OrdinalIgnoreCase) || type.Contains("lug", StringComparison.OrdinalIgnoreCase))
                return new Device(lugs, "MLO");
            var hasRating = rating.Any(c => c is >= '1' and <= '9');
            return hasRating || type.Contains("MCB", StringComparison.OrdinalIgnoreCase) || type.Contains("breaker", StringComparison.OrdinalIgnoreCase)
                ? new Device(breaker, hasRating ? rating : "")
                : null;
        }
    }

    /// <summary>Which way of its board a line belongs to: loads of one circuit share a way.</summary>
    public static string KeyOf(SysEdge edge) =>
        edge.Metadata.GetValueOrDefault(OneLineView.CircuitIdKey) is { } circuit
            ? Convert.ToString(circuit, CultureInfo.InvariantCulture)!
            : edge.TargetId;

    public bool HasWay(string key) => _ways.ContainsKey(key);

    /// <summary>Takes the real size of the texts. <paramref name="label"/> is the name of the board.</summary>
    public void Measure(MeasureLabel measure, (double Width, double Height) label) => (_measure, _label) = (measure, label);

    /// <summary>How far a way reaches to the left and right of its line, its rating included.</summary>
    public (double Left, double Right) Reach(string key) => Reach(_ways[key]);

    private (double Left, double Right) Reach(Device? way)
    {
        if (way is not { } device) return (TextGap, TextGap);
        var half = device.Glyph.Width / 2;
        return (half + TextGap, half + TextGap + (device.Text.Length == 0 ? 0 : _measure(device.Text, TextSize).Width));
    }

    /// <summary>The length of line a device needs, with a lead at both ends and its text clear of what is above and below.</summary>
    private double Drop(Device? way) => way is not { } device
        ? 2 * Lead
        : Math.Max(device.Glyph.Height + 2 * Lead, device.Text.Length == 0 ? 0 : _measure(device.Text, TextSize).Height + 2 * TextGap);

    /// <summary>Half the width of the board when its ways are at these distances from its centre.</summary>
    public double HalfWidth(IReadOnlyDictionary<string, double> ways)
    {
        var (left, right) = Reach(_main);
        var half = _ways.Count == 0
            ? Math.Max(right, _label.Width / 2) + Pad
            : Math.Max(right, left + _label.Width) + Pad;
        foreach (var (key, x) in ways)
        {
            var reach = Reach(key);
            half = Math.Max(half, Math.Max(reach.Left - x, reach.Right + x) + Pad);
        }

        return Math.Max(half, (_feeds - 1) * FeedSpacing + Pad);
    }

    /// <summary>Ways side by side in the order given, for a board that has not been placed yet.</summary>
    public IReadOnlyDictionary<string, double> SideBySide()
    {
        var result = new Dictionary<string, double>();
        double edge = 0;
        foreach (var key in _ways.Keys)
        {
            var (left, right) = Reach(key);
            result[key] = edge + left;
            edge += left + right + Pad;
        }

        if (result.Count == 0) return result;
        var centre = (result.Values.Min() + result.Values.Max()) / 2;
        return result.ToDictionary(w => w.Key, w => w.Value - centre);
    }

    /// <summary>
    /// The symbol with its ways at these distances from its centre, and where the centre of the name goes.
    /// </summary>
    public (SymbolGlyph Glyph, (double X, double Y) LabelAt) Draw(IReadOnlyDictionary<string, double> ways)
    {
        var half = HalfWidth(ways);
        var bus = Drop(_main);
        double height, labelX, labelY;
        if (_ways.Count == 0)
        {
            labelX = 0;
            labelY = bus + 4 + _label.Height / 2;
            height = bus + _label.Height + Pad;
        }
        else
        {
            bus = Math.Max(bus, _label.Height + Pad);
            height = bus + _ways.Values.Max(Drop);
            labelX = -half + Pad + _label.Width / 2;
            labelY = bus > _label.Height + 2 * Pad ? Pad + _label.Height / 2 : (bus - BusHeight) / 2;
        }

        var top = -height / 2;
        var paths = new List<GlyphPath>();
        var images = new List<GlyphImage>();
        var texts = new List<GlyphText>();
        var ports = new List<GlyphPort>();
        AddOutline();

        for (var i = 0; i < Math.Max(1, _feeds); i++)
        {
            var x = i * FeedSpacing;
            ports.Add(new GlyphPort(x, top, Side.Top, Name: NumberText.Invariant($"{FeedPrefix}{i + 1}")));
            if (i > 0) Line(x, top, x, top + Lead / 2);
        }

        if (_feeds > 1) Line(0, top + Lead / 2, (_feeds - 1) * FeedSpacing, top + Lead / 2);
        AddDevice(_main, 0, top, top + bus);

        // Ends short of the box, so that the two do not read as one line.
        var reach = _ways.Count == 0 ? Math.Min(half - Pad / 2, 14) : half - Pad / 2;
        double busTop = top + bus - BusHeight / 2, busBottom = busTop + BusHeight;
        paths.Add(new GlyphPath(
            NumberText.Invariant($"M {-reach} {busTop} L {reach} {busTop} L {reach} {busBottom} L {-reach} {busBottom} Z"), GlyphFill.Solid));

        foreach (var (key, device) in _ways)
        {
            var x = ways[key];
            AddDevice(device, x, top + bus, -top);
            ports.Add(new GlyphPort(x, -top, Side.Bottom, Name: key));
        }

        var glyph = new SymbolGlyph
        {
            Width = 2 * half, Height = height, CanRotate = false,
            Paths = paths, Images = images, Texts = texts, Ports = ports,
        };
        return (glyph, (labelX, top + labelY));

        // A device halfway down a line, or only the line.
        void AddDevice(Device? device, double x, double from, double to)
        {
            if (device is not { } d)
            {
                Line(x, from, x, to);
                return;
            }

            double y = (from + to) / 2, halfHeight = d.Glyph.Height / 2;
            Line(x, from, x, y - halfHeight);
            Line(x, y + halfHeight, x, to);
            paths.AddRange(d.Glyph.Paths.Select(p => p with { X = p.X + x, Y = p.Y + y }));
            images.AddRange(d.Glyph.Images.Select(i => i with { X = i.X + x, Y = i.Y + y }));
            texts.AddRange(d.Glyph.Texts.Select(t => t with { X = t.X + x, Y = t.Y + y }));
            if (d.Text.Length > 0)
                texts.Add(new GlyphText(d.Text, x + d.Glyph.Width / 2 + TextGap + _measure(d.Text, TextSize).Width / 2, y, TextSize));
        }

        void Line(double x1, double y1, double x2, double y2) =>
            paths.Add(new GlyphPath(NumberText.Invariant($"M {x1} {y1} L {x2} {y2}")));

        void AddOutline()
        {
            if (_outline == BoardOutline.Solid)
                paths.Add(new GlyphPath(NumberText.Invariant($"M {-half} {top} L {half} {top} L {half} {-top} L {-half} {-top} Z"), GlyphFill.Body));
            if (_outline != BoardOutline.Dashed) return;
            Dashes(-half, top, half, top);
            Dashes(half, top, half, -top);
            Dashes(half, -top, -half, -top);
            Dashes(-half, -top, -half, top);
        }

        // An odd number of equal pieces, so every corner is drawn.
        void Dashes(double x1, double y1, double x2, double y2)
        {
            var length = Math.Abs(x2 - x1) + Math.Abs(y2 - y1);
            var pieces = 2 * (int)Math.Round((length / Dash - 1) / 2) + 1;
            var data = Enumerable.Range(0, pieces / 2 + 1).Select(i =>
            {
                double a = 2.0 * i / pieces, b = (2.0 * i + 1) / pieces;
                return NumberText.Invariant(
                    $"M {x1 + a * (x2 - x1)} {y1 + a * (y2 - y1)} L {x1 + b * (x2 - x1)} {y1 + b * (y2 - y1)}");
            });
            paths.Add(new GlyphPath(string.Join(" ", data)));
        }
    }

    private static string Rating(SysEdge edge, string format)
    {
        // Leaves the text out rather than showing a marker for something the circuit does not have.
        if (LabelResolver.ExtractParameterNames(format).Any(p => string.IsNullOrWhiteSpace(Text(edge.Metadata, p)))) return "";
        var circuit = new SysNode { Id = edge.TargetId, ElementId = 0, Kind = NodeKind.CircuitSummary, Metadata = edge.Metadata };
        return LabelResolver.Resolve(circuit, new LabelDef { Format = format, FallbackFormat = " " }).Trim();
    }

    /// <summary>Symbols are drawn along a line from left to right; in a board that line runs down.</summary>
    private static SymbolGlyph Upright(SymbolGlyph glyph) =>
        glyph.CanRotate && !glyph.Ports.Any(p => p.Side is Side.Top or Side.Bottom) ? glyph.QuarterTurned() : glyph;

    private static string? Text(IReadOnlyDictionary<string, object?> metadata, string key) =>
        Convert.ToString(metadata.GetValueOrDefault(key), CultureInfo.InvariantCulture);
}
