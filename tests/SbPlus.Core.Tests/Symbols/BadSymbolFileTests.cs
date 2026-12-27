using System.Text.Json;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

/// <summary>A mistake in a symbol file or in the folder setting is reported. It never stops the add-in from starting.</summary>
public sealed class BadSymbolFileTests : IDisposable
{
    private const string Good = """{ "width": 10, "height": 5, "paths": [ { "data": "M 0 0 L 1 1" } ] }""";

    private readonly string _folder = Directory.CreateTempSubdirectory("sbplus-bad").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private SymbolCatalog LoadWithGood(string bad)
    {
        File.WriteAllText(Path.Combine(_folder, "Bad.json"), bad);
        File.WriteAllText(Path.Combine(_folder, "Good.json"), Good);
        return SymbolCatalog.Load(_folder);
    }

    [Theory]
    [InlineData("a|b.png", "is not in the symbol folder")]
    [InlineData("<name>.png", "is not in the symbol folder")]
    [InlineData("a\"b.png", "is not in the symbol folder")]
    [InlineData("a\0b.png", "is not in the symbol folder")]
    [InlineData("a\tb.JPG", "is not in the symbol folder")]
    [InlineData("a?*.png", "is not in the symbol folder")]
    [InlineData("a|b.txt", "must be a PNG or JPEG")]
    [InlineData("a|b", "must be a PNG or JPEG")]
    [InlineData("a|b.png ", "must be a PNG or JPEG")]
    public void PictureNameThatNoFileCanHave_IsReported(string file, string problem)
    {
        var catalog = LoadWithGood($$"""{ "width": 10, "height": 5, "images": [ { "file": {{JsonSerializer.Serialize(file)}} } ] }""");

        Assert.Equal($"Bad.json: image \"{file}\" {problem}", Assert.Single(catalog.Problems));
        Assert.Equal(["Good"], catalog.CustomNames);
    }

    [Theory]
    [InlineData("paths", """[ null ]""")]
    [InlineData("images", """[ null ]""")]
    [InlineData("ports", """[ null ]""")]
    [InlineData("texts", """[ null ]""")]
    public void EmptyEntryInAList_IsReported(string list, string value)
    {
        var paths = list == "paths" ? "" : """ "paths": [ { "data": "M 0 0 L 1 1" } ],""";
        var catalog = LoadWithGood($$"""{ "width": 10, "height": 5,{{paths}} "{{list}}": {{value}} }""");

        Assert.Equal($"Bad.json: \"{list}\" has an entry that is null", Assert.Single(catalog.Problems));
        Assert.Equal(["Good"], catalog.CustomNames);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a|b")]
    [InlineData("<symbols>")]
    [InlineData("C:\\a\"b")]
    [InlineData("C:\\a:b\\c")]
    [InlineData("C:\\a\0b")]
    [InlineData("\\\\")]
    [InlineData("::")]
    public void FolderThatCannotExist_GivesTheBuiltInSymbols(string folder)
    {
        var catalog = SymbolCatalog.Load(folder);
        Assert.Empty(catalog.CustomNames);
        Assert.Empty(catalog.Problems);
        Assert.NotNull(catalog.Get(nameof(SymbolKind.ControlValve)));
    }

    [Theory]
    [InlineData("a|b")]
    [InlineData("a\0b")]
    public void ParseWithAFolderThatCannotExist_ReportsThePicture(string folder)
    {
        var error = Assert.Throws<FormatException>(() =>
            SymbolFile.Parse("""{ "width": 10, "height": 5, "images": [ { "file": "a.png" } ] }""", folder));
        Assert.Equal("image \"a.png\" is not in the symbol folder", error.Message);
    }
}
