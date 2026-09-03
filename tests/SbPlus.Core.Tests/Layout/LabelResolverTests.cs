using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class LabelResolverTests
{
    [Fact]
    public void Equipment_WithMark_FormatsIdNewlineMark()
    {
        var node = MakeNode(NodeKind.Equipment, 42, metadata: new() { ["Mark"] = "AHU-1" });
        var config = NodeSymbolCatalog.Get(NodeKind.Equipment);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(42)\nAHU-1", label);
    }

    [Fact]
    public void Equipment_MarkAbsent_RendersMarker()
    {
        var node = MakeNode(NodeKind.Equipment, 42);
        var config = NodeSymbolCatalog.Get(NodeKind.Equipment);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(42)\n⟨Mark?⟩", label);
    }

    [Fact]
    public void Equipment_MarkPresentButEmpty_FallsBackToId()
    {
        var node = MakeNode(NodeKind.Equipment, 42, metadata: new() { ["Mark"] = "" });
        var config = NodeSymbolCatalog.Get(NodeKind.Equipment);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(42)", label);
    }

    [Fact]
    public void Terminal_WithTypeMark_FormatsIdNewlineTypeMark()
    {
        var node = MakeNode(NodeKind.Terminal, 99, metadata: new() { ["TypeMark"] = "SD-4x4" });
        var config = NodeSymbolCatalog.Get(NodeKind.Terminal);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(99)\nSD-4x4", label);
    }

    [Fact]
    public void Terminal_TypeMarkPresentButEmpty_FallsBackToId()
    {
        var node = MakeNode(NodeKind.Terminal, 99, metadata: new() { ["TypeMark"] = "" });
        var config = NodeSymbolCatalog.Get(NodeKind.Terminal);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(99)", label);
    }

    [Fact]
    public void InlineComponent_ShowsIdOnly()
    {
        var node = MakeNode(NodeKind.InlineComponent, 77);
        var config = NodeSymbolCatalog.Get(NodeKind.InlineComponent);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("(77)", label);
    }

    [Fact]
    public void Junction_NotVisible_ReturnsSpace()
    {
        var node = MakeNode(NodeKind.Junction, 10);
        var config = NodeSymbolCatalog.Get(NodeKind.Junction);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal(" ", label);
    }

    [Fact]
    public void Segment_NotVisible_ReturnsSpace()
    {
        var node = MakeNode(NodeKind.Segment, 11);
        var config = NodeSymbolCatalog.Get(NodeKind.Segment);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal(" ", label);
    }

    [Fact]
    public void LongLabel_IsTruncated()
    {
        var longMark = new string('X', 50);
        var node = MakeNode(NodeKind.Equipment, 1, metadata: new() { ["Mark"] = longMark });
        var config = NodeSymbolCatalog.Get(NodeKind.Equipment);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal(40, label.Length);
        Assert.EndsWith("…", label);
    }

    [Fact]
    public void Interface_UsesName()
    {
        var node = MakeNode(NodeKind.Interface, 5, name: "CrossRef-1");
        var config = NodeSymbolCatalog.Get(NodeKind.Interface);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("CrossRef-1", label);
    }

    [Fact]
    public void CustomFormat_ResolvesParameter()
    {
        var node = MakeNode(NodeKind.Equipment, 1, metadata: new() { ["Tag"] = "V-01" });
        var def = new LabelDef { Format = "{Tag}", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("V-01", label);
    }

    [Fact]
    public void CustomFormat_ResolvesProperty()
    {
        var node = MakeNode(NodeKind.Equipment, 42, name: "MyEquip");
        var def = new LabelDef { Format = "[Name] ([ElementId])", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("MyEquip (42)", label);
    }

    [Fact]
    public void AbsentKey_RendersMarkerNotFallback()
    {
        var node = MakeNode(NodeKind.Equipment, 123);
        var def = new LabelDef { Format = "{NoSuchKey}", FallbackFormat = "{AlsoMissing}" };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("⟨NoSuchKey?⟩", label);
    }

    [Fact]
    public void AllPlaceholdersPresentButEmpty_FallsToElementId()
    {
        var node = MakeNode(NodeKind.Equipment, 123, metadata: new()
        {
            ["EmptyOne"] = "",
            ["EmptyTwo"] = null,
        });
        var def = new LabelDef { Format = "{EmptyOne}", FallbackFormat = "{EmptyTwo}" };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("123", label);
    }

    [Fact]
    public void MixedResolvedAndAbsent_RendersPartialWithMarker()
    {
        var node = MakeNode(NodeKind.Terminal, 42, metadata: new() { ["Type Mark"] = "TM-01" });
        var def = new LabelDef { Format = "{Type Mark} - {Airflow}", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("TM-01 - ⟨Airflow?⟩", label);
    }

    [Fact]
    public void ResolvedValueWithEmptyOther_FallsBackDespiteResolved()
    {
        var node = MakeNode(NodeKind.Terminal, 42, metadata: new()
        {
            ["Type Mark"] = "TM-01",
            ["Airflow"] = "",
        });
        var def = new LabelDef { Format = "{Type Mark} - {Airflow}", FallbackFormat = "{Type Mark}", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("TM-01", label);
    }

    [Fact]
    public void UnknownProperty_RendersMarker()
    {
        var node = MakeNode(NodeKind.Equipment, 7);
        var def = new LabelDef { Format = "[Bogus]", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("⟨Bogus?⟩", label);
    }

    [Fact]
    public void PropertyName_IsCaseInsensitive()
    {
        var node = MakeNode(NodeKind.Equipment, 42, name: "AHU");
        var def = new LabelDef { Format = "[name] ([ELEMENTID])", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("AHU (42)", label);
    }

    [Fact]
    public void MarkerLabel_RespectsMaxLength()
    {
        var node = MakeNode(NodeKind.Equipment, 1);
        var longKey = new string('X', 50);
        var def = new LabelDef { Format = $"{{{longKey}}}", MaxLength = 10 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal(10, label.Length);
        Assert.EndsWith("…", label);
    }

    [Fact]
    public void NewlineEscape_ConvertsToNewline()
    {
        var node = MakeNode(NodeKind.Equipment, 1, name: "AHU", metadata: new() { ["Mark"] = "M1" });
        var def = new LabelDef { Format = "[Name]\\n{Mark}", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("AHU\nM1", label);
    }

    [Fact]
    public void ExtractParameterNames_FindsParamTokens()
    {
        var names = LabelResolver.ExtractParameterNames("([ElementId])\\n{Mark}/{TypeMark}");

        Assert.Equal(2, names.Count);
        Assert.Contains("Mark", names);
        Assert.Contains("TypeMark", names);
    }

    [Fact]
    public void ParameterWithSpaces_Resolves()
    {
        var node = MakeNode(NodeKind.Terminal, 42, metadata: new()
        {
            ["Type Mark"] = "SD-4x4",
            ["Airflow"] = "200 CFM",
        });
        var def = new LabelDef { Format = "([ElementId])\\n{Type Mark}\\n{Airflow}", MaxLength = 0 };

        var label = LabelResolver.Resolve(node, def);

        Assert.Equal("(42)\nSD-4x4\n200 CFM", label);
    }

    [Fact]
    public void ExtractParameterNames_FindsSpacedNames()
    {
        var names = LabelResolver.ExtractParameterNames("({Type Mark})\\n{Air Flow}");

        Assert.Equal(2, names.Count);
        Assert.Contains("Type Mark", names);
        Assert.Contains("Air Flow", names);
    }

    [Fact]
    public void ValidateFormat_InvalidProperty_Detected()
    {
        var errors = LabelResolver.ValidateFormat("[Bogus]/{Mark}");

        Assert.Single(errors);
        Assert.Equal("[Bogus]", errors[0]);
    }

    [Fact]
    public void ValidateFormat_InvalidParam_DetectedWithAvailableSet()
    {
        var available = new HashSet<string> { "Mark" };
        var errors = LabelResolver.ValidateFormat("[ElementId]/{NoSuch}", available);

        Assert.Single(errors);
        Assert.Equal("{NoSuch}", errors[0]);
    }

    [Fact]
    public void ValidateFormat_ValidFormat_NoErrors()
    {
        var available = new HashSet<string> { "Mark", "TypeMark" };
        var errors = LabelResolver.ValidateFormat("([ElementId])\\n{Mark}", available);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateFormat_SpacedParamName_MatchesAvailableSet()
    {
        var available = new HashSet<string> { "Type Mark", "Airflow" };
        var errors = LabelResolver.ValidateFormat("{Type Mark} - {Airflow}", available);

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateFormat_SpacedParamName_NotInAvailableSet_Detected()
    {
        var available = new HashSet<string> { "Type Mark" };
        var errors = LabelResolver.ValidateFormat("{Type Mark} - {Airflow}", available);

        Assert.Single(errors);
        Assert.Equal("{Airflow}", errors[0]);
    }

    [Fact]
    public void Panel_WithMark_FormatsNameNewlineMark()
    {
        var node = MakeNode(NodeKind.Panel, 50, name: "LP-1", metadata: new() { ["Mark"] = "MDP" });
        var config = NodeSymbolCatalog.Get(NodeKind.Panel);

        var label = LabelResolver.Resolve(node, config.Label);

        Assert.Equal("LP-1\nMDP", label);
    }

    private static SysNode MakeNode(
        NodeKind kind, long elementId, string? name = null,
        Dictionary<string, object?>? metadata = null)
    {
        return new SysNode
        {
            Id = $"elem_{elementId}",
            ElementId = elementId,
            Kind = kind,
            Name = name,
            Metadata = metadata ?? new Dictionary<string, object?>(),
        };
    }
}
