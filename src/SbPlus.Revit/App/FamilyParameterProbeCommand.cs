using System.Drawing;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SbPlus.Revit.App;

/// <summary>
/// Diagnostic for <c>docs/design/family-symbols.md</c>: whether hidden shared parameters can carry a symbol inside a
/// family. Works in new documents that are closed without saving and in a temporary folder that is deleted, so no open
/// model changes. Run it with <c>rvtharness reload-run probe-family-parameters</c>.
/// </summary>
[Transaction(TransactionMode.Manual)]
public class FamilyParameterProbeCommand : IExternalCommand
{
    /// <summary>Parameters of its own, so that the probe can never clash with the real ones.</summary>
    private static readonly Guid TextId = new("5d0a5b0e-6f0c-4c39-9d0b-3b8d4f6f7a11");
    private static readonly Guid ImageId = new("5d0a5b0e-6f0c-4c39-9d0b-3b8d4f6f7a12");

    private readonly List<string> _report = [];
    private Autodesk.Revit.ApplicationServices.Application _app = null!;
    private ExternalDefinition _text = null!, _image = null!;
    private string _folder = "", _template = "", _picture = "";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        _app = commandData.Application.Application;
        if (FindTemplate() is not { } template)
        {
            message = $"No generic model family template in \"{_app.FamilyTemplatePath}\".";
            return Result.Failed;
        }

        _template = template;
        _folder = Path.Combine(Path.GetTempPath(), $"SbPlusParameterProbe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        _report.Add($"Revit {_app.VersionNumber} {_app.VersionBuild}");
        var userFile = _app.SharedParametersFilename;
        try
        {
            CreateDefinitions();
            CreatePicture();
            Probe();
        }
        finally
        {
            // The shared parameter file is a setting of the user.
            _app.SharedParametersFilename = userFile;
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _report.Add($"Left behind: {_folder} ({ex.Message})");
            }
        }

        var result = string.Join(Environment.NewLine, _report);
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SystemBrowserPlus", "logs");
        Directory.CreateDirectory(logs);
        var file = Path.Combine(logs, $"FamilyParameterProbe_{_app.VersionNumber}.txt");
        File.WriteAllText(file, result);
        TaskDialog.Show("Family parameter probe", $"{result}\n\nSaved to {file}");
        return Result.Succeeded;
    }

    private void Probe()
    {
        var project = _app.NewProjectDocument(UnitSystem.Imperial);
        try
        {
            Step("1 A loaded family brings its hidden text", () =>
            {
                Load(project, SaveFamily("ProbeText", Json("first", 0), 1), overwrite: true);
                var parameter = SymbolOf(project, "ProbeText").get_Parameter(TextId);
                return $"{Shown(parameter?.AsString())}; visible: {(parameter?.Definition as InternalDefinition)?.Visible}";
            });
            foreach (var size in new[] { 4_000, 64_000, 256_000 })
            {
                Step($"2 Text of {size} characters comes back unchanged", () =>
                {
                    var text = Json("long", size);
                    Load(project, SaveFamily($"ProbeText{size}", text, 1), overwrite: true);
                    var read = SymbolOf(project, $"ProbeText{size}").get_Parameter(TextId)?.AsString();
                    return read == text ? "yes" : $"no, {text.Length} characters became {read?.Length ?? 0}";
                });
            }

            Step("3 A duplicated type keeps the text", () =>
            {
                string? copy = null;
                Change(project, () => copy = SymbolOf(project, "ProbeText").Duplicate("Copy").get_Parameter(TextId)?.AsString());
                return Shown(copy);
            });
            Step("4 Reload without overwriting parameter values", () => Reload(project, "second", 2, overwrite: false));
            Step("5 Reload with overwriting parameter values", () => Reload(project, "third", 3, overwrite: true));
            Step("6 A loaded family brings its picture", () => Picture(SymbolOf(project, "ProbeText")));
            Step("7 Parameters added to a family from inside the project", () =>
            {
                Load(project, SaveFamily("ProbePlain", null, 1), overwrite: true);
                var editor = project.EditFamily(SymbolOf(project, "ProbePlain").Family);
                try
                {
                    Change(editor, () => Embed(editor, Json("from project", 0)));
                    editor.LoadFamily(project, new LoadOptions(true));
                }
                finally
                {
                    editor.Close(false);
                }

                var symbol = SymbolOf(project, "ProbePlain");
                return $"{Shown(symbol.get_Parameter(TextId)?.AsString())}; picture: {Picture(symbol)}";
            });
            Step("8 A type copied to another project", () => Copy(project));
        }
        finally
        {
            project.Close(false);
        }
    }

    private void Step(string question, Func<string> probe)
    {
        try
        {
            _report.Add($"{question}: {probe()}");
        }
        catch (Exception ex) // One failed question must not hide the answers to the others.
        {
            _report.Add($"{question}: FAILED, {ex.GetType().Name}: {ex.Message}");
        }
    }

    private string? FindTemplate() => Directory.Exists(_app.FamilyTemplatePath)
        ? Directory.GetFiles(_app.FamilyTemplatePath, "*Generic Model.rft", SearchOption.AllDirectories)
            .OrderBy(f => f.Length).FirstOrDefault()
        : null;

    private void CreateDefinitions()
    {
        var file = Path.Combine(_folder, "parameters.txt");
        File.WriteAllText(file, "");
        _app.SharedParametersFilename = file;
        var definitions = _app.OpenSharedParameterFile().Groups.Create("SB+ probe").Definitions;
        using var text = new ExternalDefinitionCreationOptions("SBPlusProbe_Symbol", SpecTypeId.String.MultilineText) { GUID = TextId, Visible = false };
        using var image = new ExternalDefinitionCreationOptions("SBPlusProbe_Image", SpecTypeId.Reference.Image) { GUID = ImageId, Visible = false };
        _text = (ExternalDefinition)definitions.Create(text);
        _image = (ExternalDefinition)definitions.Create(image);
    }

    /// <summary>A black square with a transparent rest.</summary>
    private void CreatePicture()
    {
        _picture = Path.Combine(_folder, "probe.png");
        using var bitmap = new Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (var x = 20; x < 44; x++)
        for (var y = 20; y < 44; y++)
            bitmap.SetPixel(x, y, System.Drawing.Color.Black);
        bitmap.Save(_picture, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>Quotes, line breaks and other alphabets, as symbol files have.</summary>
    private static string Json(string name, int size) => $"{{\n  \"name\": \"{name} \u00b0 \u03a9\",\n  \"data\": \"{new string('L', size)}\"\n}}";

    /// <summary>Saves a family that is a cube. Another size makes the file a real change to one loaded before.</summary>
    private string SaveFamily(string name, string? text, double size)
    {
        var family = _app.NewFamilyDocument(_template);
        try
        {
            Change(family, () =>
            {
                XYZ[] corners = [XYZ.Zero, new(size, 0, 0), new(size, size, 0), new(0, size, 0)];
                var loop = new CurveArray();
                for (var i = 0; i < corners.Length; i++)
                    loop.Append(Line.CreateBound(corners[i], corners[(i + 1) % corners.Length]));
                var profile = new CurveArrArray();
                profile.Append(loop);
                var plane = SketchPlane.Create(family, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                family.FamilyCreate.NewExtrusion(true, profile, plane, size);
                // The same type name in every version, so that a reload updates the type.
                family.FamilyManager.NewType("Standard");
                if (text is not null) Embed(family, text);
            });

            // The file name is the family name, so every version needs a folder of its own.
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, Guid.NewGuid().ToString("N"))).FullName, $"{name}.rfa");
            family.SaveAs(path);
            return path;
        }
        finally
        {
            family.Close(false);
        }
    }

    private void Embed(Document family, string text)
    {
        var manager = family.FamilyManager;
        var symbol = manager.AddParameter(_text, GroupTypeId.Data, false);
        var picture = manager.AddParameter(_image, GroupTypeId.Data, false);
        using var options = new ImageTypeOptions(_picture, false, ImageTypeSource.Import);
        var image = ImageType.Create(family, options);
        foreach (FamilyType type in manager.Types)
        {
            if (string.IsNullOrWhiteSpace(type.Name)) continue;
            manager.CurrentType = type;
            manager.Set(symbol, text);
            manager.Set(picture, image.Id);
        }
    }

    private static void Load(Document project, string path, bool overwrite)
    {
        var loaded = false;
        Change(project, () => loaded = project.LoadFamily(path, new LoadOptions(overwrite), out _));
        if (!loaded) throw new InvalidOperationException($"{Path.GetFileName(path)} was not loaded");
    }

    private string Reload(Document project, string text, double size, bool overwrite)
    {
        Load(project, SaveFamily("ProbeText", Json(text, 0), size), overwrite);
        return Shown(SymbolOf(project, "ProbeText").get_Parameter(TextId)?.AsString());
    }

    private static string Picture(FamilySymbol symbol)
    {
        if (symbol.get_Parameter(ImageId)?.AsElementId() is not { } id || symbol.Document.GetElement(id) is not ImageType image)
            return "no";
        using var bitmap = image.GetImage();
        return bitmap is null
            ? "yes, but it cannot be read"
            : $"yes, {bitmap.Width} x {bitmap.Height}, transparent: {bitmap.GetPixel(0, 0).A == 0}";
    }

    private string Copy(Document project)
    {
        var other = _app.NewProjectDocument(UnitSystem.Imperial);
        try
        {
            using var options = new CopyPasteOptions();
            Change(other, () => ElementTransformUtils.CopyElements(
                project, [SymbolOf(project, "ProbeText").Id], other, Transform.Identity, options));
            var copy = SymbolOf(other, "ProbeText");
            return $"{Shown(copy.get_Parameter(TextId)?.AsString())}; picture: {Picture(copy)}";
        }
        finally
        {
            other.Close(false);
        }
    }

    private static FamilySymbol SymbolOf(Document document, string family)
    {
        using var symbols = new FilteredElementCollector(document);
        return symbols.OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .First(s => s.Family.Name == family && s.Name != "Copy");
    }

    private static string Shown(string? text) => text is null ? "no text" : text.Replace("\r", "").Replace("\n", " ");

    private static void Change(Document document, Action change)
    {
        using var transaction = new Transaction(document, "Family parameter probe");
        transaction.Start();
        change();
        if (transaction.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit did not keep the change");
    }

    private sealed class LoadOptions(bool overwrite) : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = overwrite;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = overwrite;
            return true;
        }
    }
}
