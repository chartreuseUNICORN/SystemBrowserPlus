using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>
/// Graphs come from the real assembler and view. Assertions are about relations (below, left
/// of, centred), so spacing can change freely.
/// </summary>
public class OneLineLayoutTests
{
    private static readonly OneLineSettings Everything = new() { Depth = LoadDepth.EveryCircuit };

    /// <summary>A power circuit with the metadata the extractor writes.</summary>
    private static CircuitRecord Circuit(long id, string number, params long[] elements) => new()
    {
        Id = id,
        ElementIds = elements,
        Metadata = new() { [OneLineView.CircuitIdKey] = id, ["CircuitNumber"] = number },
    };

    private static CircuitRecord Unused(long id, string number, CircuitKind kind) =>
        Circuit(id, number) with { Kind = kind };

    /// <summary>Elements from 50 up are receptacles, from 10 up lights, the rest equipment.</summary>
    private static SystemGraph Build(
        long root, Dictionary<long, List<CircuitRecord>> circuits, OneLineSettings? view = null)
    {
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, root, circuits, id => id switch
        {
            >= 50 => new ElectricalElement(NodeKind.Terminal, $"R{id}", "Electrical Fixtures"),
            >= 10 => new ElectricalElement(NodeKind.Terminal, $"L{id}", "Lighting Fixtures"),
            _ => new ElectricalElement(NodeKind.Equipment, $"E{id}", "Electrical Equipment"),
        });
        return OneLineView.Apply(builder.Build(), view ?? new OneLineSettings());
    }

    private static Dictionary<string, (double Width, double Height)> Uniform(SystemGraph graph) =>
        graph.Nodes.ToDictionary(n => n.Id, _ => (40.0, 20.0));

    /// <summary>Places the graph and checks what must hold for every graph.</summary>
    private static Dictionary<string, PlacedNode> Place(
        SystemGraph graph, OneLineLayoutOptions? options = null,
        Dictionary<string, (double Width, double Height)>? sizes = null)
    {
        sizes ??= Uniform(graph);
        var placement = new OneLineLayout(options).Place(graph, sizes);

        Assert.Empty(placement.Floors);
        Assert.Equal(graph.Nodes.Select(n => n.Id).Order(), placement.Nodes.Select(n => n.NodeId).Order());
        for (var i = 0; i < placement.Nodes.Count; i++)
        {
            for (var j = i + 1; j < placement.Nodes.Count; j++)
            {
                var (a, b) = (placement.Nodes[i], placement.Nodes[j]);
                var (sizeA, sizeB) = (sizes[a.NodeId], sizes[b.NodeId]);
                Assert.True(
                    Math.Abs(a.X - b.X) >= (sizeA.Width + sizeB.Width) / 2 - 1e-6
                    || Math.Abs(a.Y - b.Y) >= (sizeA.Height + sizeB.Height) / 2 - 1e-6,
                    $"{a} overlaps {b}");
            }
        }

        return placement.Nodes.ToDictionary(n => n.NodeId);
    }

    /// <summary>The ids in one row, left to right.</summary>
    private static string[] Row(Dictionary<string, PlacedNode> placed, string sample) =>
        placed.Values.Where(p => p.Y == placed[sample].Y).OrderBy(p => p.X).Select(p => p.NodeId).ToArray();

    [Fact]
    public void Circuits_RunLeftToRightByFirstPole()
    {
        var graph = Build(1, new()
        {
            [1] = [Circuit(100, "10", 10), Circuit(101, "2,4,6", 11), Circuit(102, "1", 12), Circuit(103, "3", 13)],
        }, Everything);

        Assert.Equal(["elem_12", "elem_11", "elem_13", "elem_10"], Row(Place(graph), "elem_10"));
        Assert.Equal(["elem_12", "elem_13", "elem_11", "elem_10"],
            Row(Place(graph, new OneLineLayoutOptions { SlotOrder = SlotOrder.OddEven }), "elem_10"));
    }

    [Fact]
    public void PrefixedCircuitNumbers_SortByNumber()
    {
        var graph = Build(1, new()
        {
            [1] = [Circuit(100, "LP1-10,12", 10), Circuit(101, "LP1-9", 11), Circuit(102, "LP1-2", 12)],
        }, Everything);

        Assert.Equal(["elem_12", "elem_11", "elem_10"], Row(Place(graph), "elem_10"));
    }

    [Fact]
    public void UnnumberedCircuits_FollowTheNumberedOnes()
    {
        var graph = Build(1, new()
        {
            [1] = [new CircuitRecord { Id = 100, ElementIds = [10] }, Circuit(101, "<unnamed>", 11), Circuit(102, "7", 12)],
        }, Everything);

        // The circuit without metadata is what a data or fire alarm system produces.
        Assert.Equal(["elem_12", "elem_10", "elem_11"], Row(Place(graph), "elem_10"));
    }

    [Fact]
    public void EveryCircuit_LoadsHangBelowTheirBoardAndSubPanelsKeepTheirOwnBand()
    {
        var placed = Place(Build(1, new()
        {
            [1] = [Circuit(100, "1", 10, 11), Circuit(101, "2", 2), Circuit(102, "3", 12)],
            [2] = [Circuit(103, "1", 13), Circuit(104, "2", 14), Circuit(105, "3", 50)],
        }, Everything));

        Assert.Equal(["elem_10", "elem_11", "elem_2", "elem_12"], Row(placed, "elem_2"));
        Assert.Equal(["elem_13", "elem_14", "elem_50"], Row(placed, "elem_13"));
        Assert.True(placed["elem_1"].Y > placed["elem_2"].Y && placed["elem_2"].Y > placed["elem_13"].Y);
        Assert.Equal((placed["elem_10"].X + placed["elem_12"].X) / 2, placed["elem_1"].X, 6);
        Assert.Equal((placed["elem_13"].X + placed["elem_50"].X) / 2, placed["elem_2"].X, 6);
        Assert.True(placed["elem_11"].X < placed["elem_13"].X && placed["elem_50"].X < placed["elem_12"].X);
    }

    [Fact]
    public void DefaultView_PlacesBoardsAndUnusedWaysAtTheirCircuitNumber()
    {
        var placed = Place(Build(1, new()
        {
            [1] =
            [
                Unused(100, "4", CircuitKind.Space), Circuit(101, "5", 3), Unused(102, "2", CircuitKind.Spare),
                Circuit(103, "3", 2), Circuit(104, "1", 10),
            ],
            [2] = [Circuit(105, "1", 11)],
        }));

        Assert.DoesNotContain("elem_10", placed.Keys);
        Assert.Equal(["circuit_102", "elem_2", "circuit_100", "elem_3"], Row(placed, "elem_2"));
    }

    [Fact]
    public void GroupedLoadsAndCountNotes_FollowTheNumberedCircuits()
    {
        var placed = Place(Build(1, new()
        {
            [1] =
            [
                Unused(100, "1", CircuitKind.Spare), Circuit(101, "2", 10), Circuit(102, "3", 50),
                Circuit(103, "42", 2),
            ],
            [2] = [],
        }, new OneLineSettings { Depth = LoadDepth.GroupLoads, Spares = SpareDisplay.Count }));

        Assert.Equal(
            ["elem_2", "elem_1_loads_Electrical Fixtures", "elem_1_loads_Lighting Fixtures", "elem_1_unused"],
            Row(placed, "elem_2"));
    }

    [Fact]
    public void TwoFeedsAtTheSameHeight_PlaceTheSwitchUnderTheFirstBoard()
    {
        // 1 = service, 2 = normal board, 3 = emergency board, 4 = transfer switch, 5 = its panel
        var placed = Place(Build(1, new()
        {
            [1] = [Circuit(100, "1", 3), Circuit(101, "2", 2)],
            [2] = [Circuit(102, "1", 4)],
            [3] = [Circuit(103, "1", 4)],
            [4] = [Circuit(104, "1", 5)],
        }));

        Assert.Equal(placed["elem_2"].X, placed["elem_4"].X, 6);
        Assert.Equal(placed["elem_4"].X, placed["elem_5"].X, 6);
        Assert.True(placed["elem_4"].Y < placed["elem_2"].Y);
    }

    [Fact]
    public void TwoFeedsAtDifferentHeights_PlaceTheSwitchBelowBoth()
    {
        // The service feeds the switch 4 directly and through boards 2 and 3.
        var placed = Place(Build(1, new()
        {
            [1] = [Circuit(100, "1", 4), Circuit(101, "2", 2)],
            [2] = [Circuit(102, "1", 3)],
            [3] = [Circuit(103, "1", 4)],
        }));

        Assert.True(placed["elem_4"].Y < placed["elem_3"].Y);
        Assert.Equal(placed["elem_3"].X, placed["elem_4"].X, 6);
    }

    [Fact]
    public void BoardsThatFeedEachOther_StartAtTheBoardTheDrawingIsFor()
    {
        // 2 and 3 feed each other; 1 hangs off 3 and has the lowest id, but is not a source.
        var placed = Place(Build(3, new()
        {
            [3] = [Circuit(100, "1", 2), Circuit(101, "2", 1)],
            [2] = [Circuit(102, "1", 3)],
            [1] = [],
        }));

        Assert.True(placed["elem_3"].Y > placed["elem_2"].Y);
        Assert.Equal(["elem_2", "elem_1"], Row(placed, "elem_1"));
    }

    [Fact]
    public void SeparateSources_StandSideBySideAtTheTop()
    {
        var graph = GraphMerger.Merge(
        [
            Build(2, new() { [2] = [Circuit(200, "1", 20), Circuit(201, "2", 21)] }, Everything),
            Build(1, new() { [1] = [Circuit(100, "1", 10), Circuit(101, "2", 11)] }, Everything),
        ]);

        var placed = Place(graph);

        Assert.Equal(["elem_1", "elem_2"], Row(placed, "elem_1"));
        Assert.Equal(["elem_10", "elem_11", "elem_20", "elem_21"], Row(placed, "elem_10"));
    }

    [Fact]
    public void WideBoardOverUnevenCircuits_StaysInsideItsOwnBand()
    {
        // Midway between the circuits is far from the middle of the band, so the wide board 2
        // sticks out to the left of its own circuits, towards load 10.
        var graph = Build(1, new()
        {
            [1] = [Circuit(100, "1", 10), Circuit(101, "2", 2)],
            [2] = [Circuit(102, "1", 11), Circuit(103, "2", 12)],
        }, Everything);
        var sizes = Uniform(graph);
        sizes["elem_2"] = (900, 20);
        sizes["elem_12"] = (600, 20);

        Place(graph, sizes: sizes);
    }

    [Fact]
    public void UnconnectedNodes_StackToTheRightWithoutOverlap()
    {
        var graph = Build(1, new() { [1] = [Circuit(100, "1", 10)] }, Everything);
        graph = graph with
        {
            Nodes =
            [
                .. graph.Nodes,
                .. new long[] { 90, 91, 92 }.Select(id => new SysNode
                    { Id = $"elem_{id}", ElementId = id, Kind = NodeKind.Apparatus }),
            ],
        };
        var sizes = Uniform(graph);
        sizes["elem_90"] = (20, 80);
        sizes["elem_92"] = (60, 80);

        var placed = Place(graph, sizes: sizes);

        Assert.All(new[] { "elem_90", "elem_91", "elem_92" }, id => Assert.True(placed[id].X > placed["elem_1"].X + 100));
        Assert.True(placed["elem_90"].Y > placed["elem_91"].Y && placed["elem_91"].Y > placed["elem_92"].Y);
    }

    [Fact]
    public void EmptyGraph_PlacesNothing()
    {
        Assert.Empty(Place(new SystemGraph { SystemTypeName = "PowerCircuit", Discipline = Discipline.Electrical }));
    }

    [Fact]
    public void RandomNetworks_NeverOverlapAndIgnoreInputOrder()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var source = RandomNetwork(random);
            var shuffled = source with { Nodes = Shuffle(source.Nodes), Edges = Shuffle(source.Edges) };
            var view = new OneLineSettings
            {
                Depth = (LoadDepth)random.Next(3),
                Spares = (SpareDisplay)random.Next(3),
            };
            var graph = OneLineView.Apply(source, view);
            var other = OneLineView.Apply(shuffled, view);
            var sizes = graph.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal)
                .ToDictionary(n => n.Id, _ => (random.Next(5, 400) * 1.0, random.Next(5, 120) * 1.0));

            Place(graph, sizes: sizes);
            Assert.Equal(new OneLineLayout().Place(graph, sizes).Nodes, new OneLineLayout().Place(other, sizes).Nodes);

            List<T> Shuffle<T>(IEnumerable<T> items) => items.OrderBy(_ => random.Next()).ToList();
        }
    }

    /// <summary>One or two sources. Any board may feed any other, so double feeds and cycles are common.</summary>
    private static SystemGraph RandomNetwork(Random random)
    {
        var circuits = new Dictionary<long, List<CircuitRecord>>();
        long next = 1000;
        var boards = random.Next(2, 10);
        for (long board = 1; board <= boards; board++)
        {
            circuits[board] = Enumerable.Range(1, random.Next(0, 7)).Select(_ =>
            {
                // Numbers repeat and are sometimes missing.
                var number = random.Next(6) == 0 ? "" : random.Next(1, 12).ToString();
                return random.Next(4) switch
                {
                    0 => Circuit(next++, number, random.Next(1, 10)),
                    1 => Unused(next++, number, random.Next(2) == 0 ? CircuitKind.Spare : CircuitKind.Space),
                    _ => Circuit(next++, number, random.Next(10, 90), random.Next(10, 90)),
                };
            }).ToList();
        }

        // Merging drops the second line between two nodes, so half of the networks have one source.
        var first = Build(1, circuits, Everything);
        return random.Next(2) == 0 ? first : GraphMerger.Merge([first, Build(2, circuits, Everything)]);
    }
}
