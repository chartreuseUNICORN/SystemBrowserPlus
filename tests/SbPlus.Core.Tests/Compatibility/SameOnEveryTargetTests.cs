using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Layout.Constructive;
using Xunit;

namespace SbPlus.Core.Tests.Compatibility;

/// <summary>
/// The tests run on .NET 8 and on .NET Framework, so a fixed expected text fails on the target that differs.
/// The expected texts are what .NET 8 writes.
/// </summary>
public sealed class SameOnEveryTargetTests
{
    [Theory]
    [InlineData(0.1 + 0.2, "0.30000000000000004")]
    [InlineData(0.1, "0.1")]
    [InlineData(-0.0, "-0")]
    [InlineData(1020.3199999999997, "1020.3199999999997")]
    [InlineData(2023347301156851.25, "2023347301156851.2")]
    [InlineData(1e15, "1000000000000000")]
    [InlineData(1e16, "10000000000000000")]
    [InlineData(1e17, "1E+17")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1E-05")]
    [InlineData(double.MaxValue, "1.7976931348623157E+308")]
    [InlineData(double.Epsilon, "5E-324")]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    public void Double_WithoutFormat(double value, string expected)
    {
        Assert.Equal(expected, NumberText.Invariant($"{value}"));
        Assert.Equal(expected, new StringBuilder().Append(CultureInfo.InvariantCulture, $"{value}").ToString());
    }

    [Theory]
    [InlineData(0.1f, "0.1")]
    [InlineData(16777216f, "16777216")]
    [InlineData(1e9f, "1E+09")]
    [InlineData(0.33333334f, "0.33333334")]
    public void Float_WithoutFormat(float value, string expected) =>
        Assert.Equal(expected, NumberText.Invariant($"{value}"));

    [Theory]
    [InlineData(2.675, "2.67", "2.68")]
    [InlineData(0.125, "0.12", "0.13")]
    [InlineData(0.375, "0.38", "0.38")]
    [InlineData(-0.001, "-0.00", "-0")]
    [InlineData(-12.5, "-12.50", "-12.5")]
    [InlineData(1e20, "100000000000000000000.00", "100000000000000000000")]
    public void Double_WithFormat(double value, string fixedTwo, string upToTwo)
    {
        Assert.Equal(fixedTwo, NumberText.Invariant($"{value:F2}"));
        Assert.Equal(upToTwo, NumberText.Invariant($"{value:0.##}"));
    }

    [Fact]
    public void Numbers_FollowTheCultureThatIsAskedFor()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("0,30000000000000004 -1,50 7", NumberText.Format($"{0.1 + 0.2} {-1.5:F2} {7}", german));

        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = german;
        try
        {
            Assert.Equal("0,30000000000000004", NumberText.Of(0.1 + 0.2));
            Assert.Equal("text", NumberText.Of("text"));
            Assert.Null(NumberText.Of(null));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Svg_WritesNumbersTheSame()
    {
        const string symbol = """
            {
              "width": 40, "height": 24, "paths": [ { "data": "M -20 -12 L 20 12" } ],
              "ports": [ { "side": "Left" }, { "side": "Right" } ],
              "texts": [ { "text": "A", "x": -0.001, "y": 0.125, "size": 7.300000000000001 } ]
            }
            """;
        var folder = Directory.CreateTempSubdirectory("sbplus-svg").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Mine.json"), symbol);
            var settings = new DisciplineSettings { ComponentRules = [new ComponentRule { Match = "Pipe Accessories", Symbol = "Mine" }] };
            var node = new SysNode { Id = "n", Kind = NodeKind.InlineComponent, ElementId = 1, Name = "n", Category = "Pipe Accessories" };
            var system = new SystemGraph
            {
                SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "n", Nodes = [node], Edges = [],
            };
            var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
            SymbolComposer.Attach(graph, system, settings, SymbolCatalog.Load(folder));
            SchematicLayoutEngine.Layout(graph, (_, _) => (10, 10));

            Assert.Contains("<text x=\"-0\" y=\"0.13\" text-anchor=\"middle\" dominant-baseline=\"central\" " +
                "font-family=\"Arial,sans-serif\" font-size=\"7.300000000000001\"", SymbolSvg.Render(graph));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Svg_OfMsagl_WritesThePageOffsetTheSame()
    {
        var graph = PlumbingArchetypes.Draw(PlumbingArchetypes.OneLevelOnly());
        Assert.Contains("<g transform=\"translate(38.10000000000002,1020.3199999999997)\">", GraphSvg.Write(graph));
    }

    [Fact]
    public void Json_WritesNumbersTheSame()
    {
        var node = new SysNode
        {
            Id = "n", Kind = NodeKind.Equipment, ElementId = 1, Name = "n",
            Metadata = new Dictionary<string, object?> { ["a"] = 0.1, ["b"] = 0.1 + 0.2, ["c"] = 1e17, ["d"] = 0.1f },
        };
        var json = SystemGraphSerializer.Serialize(new SystemGraph
        {
            SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "n", Nodes = [node], Edges = [],
        });
        json = Regex.Replace(json, @"\s", "");
        Assert.Contains("\"a\":0.1,\"b\":0.30000000000000004,\"c\":1E+17,\"d\":0.1}", json);
    }

    [Fact]
    public void Math_IsTheSame()
    {
        for (var power = -60; power <= 60; power++) Assert.Equal(power, Math.Log2(Math.Pow(2, power)));
        Assert.Equal(1.584962500721156, Math.Log2(3), 14);
        Assert.Equal(1, Math.Clamp(5.0, 0, 1));
        Assert.Equal(0, Math.Clamp(-5.0, 0, 1));
        Assert.Throws<ArgumentException>(() => Math.Clamp(0.5, 1.0, 0.0));
        Assert.False(double.IsFinite(double.NaN));
        Assert.False(double.IsFinite(double.NegativeInfinity));
        Assert.True(double.IsFinite(double.MaxValue));
    }

    [Fact]
    public void Collections_AreTheSame()
    {
        (int Key, string Name)[] items = [(2, "a"), (1, "b"), (1, "c"), (2, "d")];
        Assert.Equal("b", items.MinBy(i => i.Key).Name);
        Assert.Equal("a", items.MaxBy(i => i.Key).Name);
        Assert.Equal(["a", "b"], items.DistinctBy(i => i.Key).Select(i => i.Name));
        Assert.Equal(["a", "b", "c"], items.SkipLast(1).Select(i => i.Name));
        Assert.Equal(["B", "a"], new[] { "a", "B" }.Order(StringComparer.Ordinal));
        Assert.Null(Array.Empty<string>().MinBy(s => s.Length));
        Assert.Throws<InvalidOperationException>(() => Array.Empty<int>().MaxBy(i => i));

        var dictionary = new Dictionary<string, int>();
        Assert.True(dictionary.TryAdd("a", 1));
        Assert.False(dictionary.TryAdd("a", 2));
        Assert.Equal(1, dictionary.GetValueOrDefault("a"));
        Assert.Equal(0, dictionary.GetValueOrDefault("b"));

        var queue = new Queue<int>([0]);
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal(0, first);
        Assert.False(queue.TryDequeue(out _));
        var stack = new Stack<int>([0]);
        Assert.True(stack.TryPop(out _));
        Assert.False(stack.TryPop(out _));
    }

    [Fact]
    public void ThrowIfNegative_GoesByTheSign()
    {
        foreach (var bad in new[] { -1, -double.Epsilon, -0.0, double.NaN, double.NegativeInfinity })
            Assert.Equal("bad", Assert.Throws<ArgumentOutOfRangeException>(() => ArgumentOutOfRangeException.ThrowIfNegative(bad)).ParamName);
        foreach (var good in new[] { 0, 1, double.Epsilon, double.PositiveInfinity, BitConverter.Int64BitsToDouble(0x7FF8000000000000) })
            ArgumentOutOfRangeException.ThrowIfNegative(good);
    }

    [Fact]
    public void MinByAndMaxBy_SkipKeysThatAreNull()
    {
        (string Name, int? Key)[] items = [("a", null), ("b", 2), ("c", null), ("d", 1), ("e", 3), ("f", 1)];
        Assert.Equal("d", items.MinBy(i => i.Key).Name);
        Assert.Equal("e", items.MaxBy(i => i.Key).Name);

        string?[] words = [null, "b", "a", null];
        Assert.Equal("a", words.MinBy(w => w));
        Assert.Equal("b", words.MaxBy(w => w));

        (string Name, string? Key)[] none = [("a", null), ("b", null)];
        Assert.Equal("a", none.MinBy(i => i.Key).Name);
        Assert.Equal("a", none.MaxBy(i => i.Key).Name);
    }

    [Fact]
    public void MinByAndMaxBy_RefuseNull()
    {
        IEnumerable<string> missing = null!;
        Func<string, int> noKey = null!;
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => missing.MinBy(s => s.Length)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => missing.MaxBy(s => s.Length)).ParamName);
        Assert.Equal("keySelector", Assert.Throws<ArgumentNullException>(() => new[] { "a" }.MinBy(noKey)).ParamName);
        Assert.Equal("keySelector", Assert.Throws<ArgumentNullException>(() => new[] { "a" }.MaxBy(noKey)).ParamName);
    }

    [Theory]
    [InlineData("5E-324", 0x1L)]
    [InlineData("2.4703282292062327e-324", 0x0L)]
    [InlineData("2.4703282292062328e-324", 0x1L)]
    [InlineData("2.2250738585072011e-308", 0xFFFFFFFFFFFFFL)]
    [InlineData("2.2250738585072014E-308", 0x10000000000000L)]
    [InlineData("1.7976931348623157E+308", 0x7FEFFFFFFFFFFFFFL)]
    [InlineData("1e999", 0x7FF0000000000000L)]
    [InlineData("1.7976931348623158e308", 0x7FEFFFFFFFFFFFFFL)]
    [InlineData("1.7976931348623159e308", 0x7FF0000000000000L)]
    [InlineData("5e308", 0x7FF0000000000000L)]
    [InlineData("-89e307", unchecked((long)0xFFF0000000000000))]
    [InlineData("1e-99999999999", 0x0L)]
    [InlineData("-0", long.MinValue)]
    [InlineData("0.30000000000000004", 0x3FD3333333333334L)]
    [InlineData("9007199254740993", 0x4340000000000000L)]
    [InlineData("9007199254740993.0000000000000000000000000000001", 0x4340000000000001L)]
    public void Json_ReadsNumbersTheSame(string number, long bits)
    {
        var json = $$$"""{"systemTypeName":"S","discipline":"Piping","rootNodeId":"n","edges":[],"nodes":[{"id":"n","kind":"Equipment","elementId":1,"name":"n","metadata":{"a":{{{number}}}}}]}""";
        var value = Assert.IsType<double>(SystemGraphSerializer.Deserialize(json).Nodes[0].Metadata["a"]);
        Assert.Equal(bits, BitConverter.DoubleToInt64Bits(value));
    }

    [Fact]
    public void Settings_KeepEveryNumber()
    {
        var random = new Random(7);
        var bytes = new byte[8];
        for (var i = 0; i < 3000; i++)
        {
            random.NextBytes(bytes);
            var value = i == 0 ? double.Epsilon : BitConverter.ToDouble(bytes, 0);
            if (!double.IsFinite(value)) continue;
            var settings = new UserSettings { Disciplines = { [Discipline.Piping] = new DisciplineSettings { RunInLength = value } } };
            var back = SettingsSerializer.Deserialize(SettingsSerializer.Serialize(settings));
            Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(back.GetDiscipline(Discipline.Piping).RunInLength));
        }
    }

    [Fact]
    public void Text_IsTheSame()
    {
        Assert.True("Pipe TAG".Contains("tag", StringComparison.OrdinalIgnoreCase));
        Assert.False("Pipe TAG".Contains("tag", StringComparison.Ordinal));
        Assert.Equal("1,2", string.Join(',', new List<string> { "1", "2" }));
        Assert.True(byte.TryParse("ff".AsSpan(), NumberStyles.HexNumber, null, out var value));
        Assert.Equal(255, value);
        Assert.False(byte.TryParse("fg".AsSpan(), NumberStyles.HexNumber, null, out _));
    }
}
