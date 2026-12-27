using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class MsaglGraphAdapterTests
{
    [Fact]
    public void EmptyGraph_ProducesEmptyMsaglGraph()
    {
        var graph = BuildGraph("Empty", []);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal("Empty", result.Label.Text);
        Assert.Empty(result.Nodes);
        Assert.Empty(result.Edges);
    }

    [Fact]
    public void EquipmentNode_MapsToBox()
    {
        var graph = BuildGraph("Test", [("A", 1, NodeKind.Equipment, "AHU")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var node = Assert.Single(result.Nodes);
        Assert.Equal(Shape.Box, node.Attr.Shape);
        Assert.Equal("(1)\n⟨Mark?⟩", node.LabelText);
    }

    [Fact]
    public void JunctionNode_MapsToDiamond()
    {
        var graph = BuildGraph("Test", [("J", 2, NodeKind.Junction, "Tee")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var node = Assert.Single(result.Nodes);
        Assert.Equal(Shape.Diamond, node.Attr.Shape);
        Assert.Equal(2, node.Attr.LabelMargin);
        Assert.Equal(" ", node.LabelText);
    }

    [Fact]
    public void Graph_LowersMinNodeSizeSoSymbolNodesShrink()
    {
        var graph = BuildGraph("Test", [("A", 1, NodeKind.Equipment, "AHU")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(3, result.Attr.MinNodeWidth);
        Assert.Equal(3, result.Attr.MinNodeHeight);
    }

    [Fact]
    public void TerminalNode_MapsToBox()
    {
        var graph = BuildGraph("Test", [("T", 3, NodeKind.Terminal, "Diffuser")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(Shape.Box, Assert.Single(result.Nodes).Attr.Shape);
    }

    [Fact]
    public void InterfaceNode_MapsToDoubleCircle()
    {
        var graph = BuildGraph("Test", [("I", 4, NodeKind.Interface, "Cross-system")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(Shape.DoubleCircle, Assert.Single(result.Nodes).Attr.Shape);
    }

    [Fact]
    public void ModeledEdge_IsSolid()
    {
        var graph = BuildGraphWithEdge(EdgeKind.Modeled);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.DoesNotContain(Style.Dashed, edge.Attr.Styles);
    }

    [Fact]
    public void LogicalEdge_IsDashed()
    {
        var graph = BuildGraphWithEdge(EdgeKind.Logical);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Contains(Style.Dashed, edge.Attr.Styles);
    }

    [Fact]
    public void EdgeWithColor_AppliesMsaglColor()
    {
        var graph = BuildGraphWithColoredEdge("#FF8000");

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(255, edge.Attr.Color.R);
        Assert.Equal(128, edge.Attr.Color.G);
        Assert.Equal(0, edge.Attr.Color.B);
    }

    [Fact]
    public void EdgeWithoutColor_UsesDefault()
    {
        var graph = BuildGraphWithEdge(EdgeKind.Modeled);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(Color.Black, edge.Attr.Color);
    }

    [Theory]
    [InlineData("#FF0000", 255, 0, 0)]
    [InlineData("#00FF00", 0, 255, 0)]
    [InlineData("#0000FF", 0, 0, 255)]
    [InlineData("#1A2B3C", 26, 43, 60)]
    public void TryParseColorHex_ValidHex_ReturnsTrue(string hex, byte r, byte g, byte b)
    {
        Assert.True(MsaglGraphAdapter.TryParseColorHex(hex, out var pr, out var pg, out var pb));
        Assert.Equal(r, pr);
        Assert.Equal(g, pg);
        Assert.Equal(b, pb);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("FF0000")]
    [InlineData("#GGHHII")]
    [InlineData("#FF00")]
    public void TryParseColorHex_InvalidHex_ReturnsFalse(string? hex)
    {
        Assert.False(MsaglGraphAdapter.TryParseColorHex(hex, out _, out _, out _));
    }

    [Fact]
    public void NodeSymbolCatalog_CoversAllKinds()
    {
        foreach (var kind in Enum.GetValues<NodeKind>())
        {
            var config = NodeSymbolCatalog.Get(kind);
            Assert.NotNull(config);
            Assert.NotNull(config.Label);
        }
    }

    [Fact]
    public void NullSettings_PreservesDefaultBehavior()
    {
        var graph = BuildGraph("Test", [("A", 1, NodeKind.Equipment, "AHU")]);

        var result1 = MsaglGraphAdapter.ToDrawingGraph(graph);
        var result2 = MsaglGraphAdapter.ToDrawingGraph(graph, null);

        var node1 = Assert.Single(result1.Nodes);
        var node2 = Assert.Single(result2.Nodes);
        Assert.Equal(node1.Attr.Shape, node2.Attr.Shape);
        Assert.Equal(node1.Attr.FillColor, node2.Attr.FillColor);
    }

    [Fact]
    public void TopToBottomLayout_AppliesRotation()
    {
        var graph = BuildGraph("Test", [("A", 1, NodeKind.Equipment, "AHU")]);
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom };

        var result = MsaglGraphAdapter.ToDrawingGraph(graph, settings);

        var sugiyama = result.LayoutAlgorithmSettings as Microsoft.Msagl.Layout.Layered.SugiyamaLayoutSettings;
        Assert.NotNull(sugiyama);
        // TB layout uses Rotation(-PI/2) — the transformation should not be identity
        Assert.NotEqual(Microsoft.Msagl.Core.Geometry.Curves.PlaneTransformation.UnitTransformation, sugiyama.Transformation);
    }

    [Fact]
    public void CategoryOverride_ChangesNodeShape()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, "AHU", "Mechanical Equipment");
        var graph = builder.Build();

        var settings = new DisciplineSettings
        {
            CategoryOverrides = new()
            {
                ["Mechanical Equipment"] = new CategorySymbolConfig { Shape = SymbolShape.Ellipse },
            },
        };

        var result = MsaglGraphAdapter.ToDrawingGraph(graph, settings);

        var node = Assert.Single(result.Nodes);
        Assert.Equal(Shape.Ellipse, node.Attr.Shape);
    }

    [Fact]
    public void HydronicGraph_ResolvesToProcessLoop_WithRectilinearRoutingAndRotation()
    {
        var result = MsaglGraphAdapter.ToDrawingGraph(BuildHydronicGraph(), new DisciplineSettings());

        var sugiyama = Assert.IsType<Microsoft.Msagl.Layout.Layered.SugiyamaLayoutSettings>(
            result.LayoutAlgorithmSettings);
        Assert.Equal(
            Microsoft.Msagl.Core.Routing.EdgeRoutingMode.Rectilinear,
            sugiyama.EdgeRoutingSettings.EdgeRoutingMode);
        Assert.NotEqual(
            Microsoft.Msagl.Core.Geometry.Curves.PlaneTransformation.UnitTransformation,
            sugiyama.Transformation);
    }

    [Fact]
    public void HydronicGraph_WithAutoProcessLayoutOff_KeepsOldLeftToRightBehaviour()
    {
        var settings = new DisciplineSettings
        {
            AutoProcessLayout = false,
            Layout = LayoutDirection.SugiyamaLeftToRight,
        };

        var result = MsaglGraphAdapter.ToDrawingGraph(BuildHydronicGraph(), settings);

        var sugiyama = Assert.IsType<Microsoft.Msagl.Layout.Layered.SugiyamaLayoutSettings>(
            result.LayoutAlgorithmSettings);
        // PlaneTransformation has no value equality, so compare the identity flag.
        Assert.True(sugiyama.Transformation.IsIdentity);
        Assert.Equal(50, sugiyama.LayerSeparation);
    }

    [Fact]
    public void PumpRole_ChangesNodeShape_OnlyWithoutSymbols()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Test", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, NodeRole.Pump, "CHWP-1")
            .Build();

        var plain = MsaglGraphAdapter.ToDrawingGraph(graph, new DisciplineSettings { UseComponentSymbols = false });
        Assert.Equal(Shape.Circle, Assert.Single(plain.Nodes).Attr.Shape);

        // With symbols, a component must look the same where no role is known.
        var symbols = MsaglGraphAdapter.ToDrawingGraph(graph);
        Assert.Equal(Shape.Box, Assert.Single(symbols.Nodes).Attr.Shape);
    }

    [Fact]
    public void CompactEdgeWithInlineComponentOnCriticalPath_IsStyledCritical()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, "A")
            .AddNode("B", 2, NodeKind.Equipment, "B");
        var edgeIndex = builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "s1", 5, NodeKind.Segment, null, 0.5);
        var graph = builder.Build() with
        {
            CriticalPath = new CriticalPathInfo
            {
                ElementIds = new HashSet<long> { 5 },
                ElementSections = new Dictionary<long, IReadOnlyCollection<int>>
                {
                    [5] = new HashSet<int> { 0 },
                },
            },
        };

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(MsaglGraphAdapter.LineWidth, edge.Attr.LineWidth);
        Assert.Equal(new Color(220, 50, 50), edge.Attr.Color);
    }

    [Fact]
    public void CompactEdgeWithoutCriticalPathElement_StaysDefaultStyle()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, "A")
            .AddNode("B", 2, NodeKind.Equipment, "B");
        var edgeIndex = builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "s1", 5, NodeKind.Segment, null, 0.5);
        var graph = builder.Build() with
        {
            CriticalPath = new CriticalPathInfo
            {
                ElementIds = new HashSet<long> { 999 },
            },
        };

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(MsaglGraphAdapter.LineWidth, edge.Attr.LineWidth);
        Assert.Equal(Color.Black, edge.Attr.Color);
    }

    private static SystemGraph BuildHydronicGraph()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddNode("A", 100, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller")
            .AddNode("B", 200, NodeKind.Equipment, NodeRole.Pump, "Pump");
        builder.AddEdge("A", "B", EdgeKind.Modeled);
        return builder.Build();
    }

    private static SystemGraph BuildGraphWithColoredEdge(string colorHex)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("ColorTest", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment, "Source")
            .AddNode("B", 200, NodeKind.Junction, "Target");
        builder.AddEdge("A", "B", EdgeKind.Modeled, colorHex);
        return builder.Build();
    }

    private static SystemGraph BuildGraph(
        string name,
        (string Id, long ElemId, NodeKind Kind, string Name)[] nodes)
    {
        var builder = new SystemGraphBuilder().SetSystemType(name, Discipline.Piping).AddSystemId(1);
        foreach (var (id, elemId, kind, nodeName) in nodes)
            builder.AddNode(id, elemId, kind, nodeName);
        return builder.Build();
    }

    private static SystemGraph BuildGraphWithEdge(EdgeKind edgeKind)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("EdgeTest", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment, "Source")
            .AddNode("B", 200, NodeKind.Junction, "Target");
        builder.AddEdge("A", "B", edgeKind);
        return builder.Build();
    }
}
