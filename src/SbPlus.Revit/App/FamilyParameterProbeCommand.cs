using System.Drawing;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SbPlus.Revit.App;

/// <summary>
/// Diagnostic for <c>docs/design/family-symbols.md</c>: whether hidden shared parameters can carry a symbol inside a
/// family. Works in new documents that are never saved and in a temporary folder that is deleted, so no open model
/// changes. It therefore does not test a family that comes from an .rfa file on disk. Run it with <c>rvtharness reload-run probe-family-parameters</c>.
/// </summary>
[Transaction(TransactionMode.Manual)]
public class FamilyParameterProbeCommand : IExternalCommand
{
    /// <summary>Parameters of its own, so that the probe can never clash with the real ones.</summary>
    private static readonly Guid TextId = new("5d0a5b0e-6f0c-4c39-9d0b-3b8d4f6f7a11");
    private static readonly Guid ImageId = new("5d0a5b0e-6f0c-4c39-9d0b-3b8d4f6f7a12");

    private const string TypeName = "Standard";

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
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SystemBrowserPlus", "logs");
        Directory.CreateDirectory(logs);
        var log = Path.Combine(logs, $"FamilyParameterProbe_{_app.VersionNumber}.txt");

        // The shared parameter file is a setting of the user. It is written down first, in case Revit does not get to put it back.
        var userFile = _app.SharedParametersFilename;
        _report.Add($"Shared parameter file before the probe: \"{userFile}\"");
        File.WriteAllLines(log, [.. _report, "The probe did not finish. If the shared parameter file is wrong now, set it to the one above."]);
        try
        {
            CreateDefinitions();
            CreatePicture();
            Probe();
        }
        catch (Exception ex)
        {
            _report.Add($"Stopped, {ex.GetType().Name}: {ex.Message}");
        }

        CleanUp("Shared parameter file not put back", () => _app.SharedParametersFilename = userFile);
        CleanUp($"Left behind: {_folder}", () => Directory.Delete(_folder, true));
        _report.Add($"Shared parameter file after the probe: \"{_app.SharedParametersFilename}\"");

        // No dialog: nobody may be there to close it.
        File.WriteAllLines(log, _report);
        return Result.Succeeded;
    }

    /// <summary>A failure is reported and does not stop what comes after it.</summary>
    private void CleanUp(string problem, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _report.Add($"{problem}, {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Probe()
    {
        var project = _app.NewProjectDocument(UnitSystem.Imperial);
        try
        {
            Step("1 A loaded family brings its hidden text", () =>
            {
                LoadNew(project, "ProbeText", Json("first", 0));
                var parameter = SymbolOf(project, "ProbeText").get_Parameter(TextId);
                return $"{Shown(parameter?.AsString())}; visible: {(parameter?.Definition as InternalDefinition)?.Visible}";
            });
            foreach (var size in new[] { 4_000, 64_000, 256_000 })
            {
                Step($"2 Text of {size} characters comes back unchanged", () =>
                {
                    var text = Json("long", size);
                    LoadNew(project, $"ProbeText{size}", text);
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
            Step("4 Reload without overwriting parameter values", () => Reload(project, "ProbeText", "second", overwrite: false));
            Step("5 Reload with overwriting parameter values", () => Reload(project, "ProbeText", "third", overwrite: true));
            Step("6 A loaded family brings its picture", () => Picture(SymbolOf(project, "ProbeText")));
            Step("7 Parameters added to a family from inside the project", () =>
            {
                LoadNew(project, "ProbePlain", null);
                Edit(project, "ProbePlain", editor => Embed(editor, Json("from project", 0)), overwrite: true);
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

    /// <summary>
    /// Loads a new family that is a cube, straight from its open document, because the harness blocks saving. The family
    /// gets its name in the project, as an unsaved document has none.
    /// </summary>
    private void LoadNew(Document project, string name, string? text)
    {
        var document = _app.NewFamilyDocument(_template);
        try
        {
            Change(document, () =>
            {
                XYZ[] corners = [XYZ.Zero, new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
                var loop = new CurveArray();
                for (var i = 0; i < corners.Length; i++)
                    loop.Append(Line.CreateBound(corners[i], corners[(i + 1) % corners.Length]));
                var profile = new CurveArrArray();
                profile.Append(loop);
                var plane = SketchPlane.Create(document, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                document.FamilyCreate.NewExtrusion(true, profile, plane, 1);
                document.FamilyManager.NewType(TypeName);
                if (text is not null) Embed(document, text);
            });
            var family = document.LoadFamily(project, new LoadOptions(true));
            Change(project, () => family.Name = name);
        }
        finally
        {
            document.Close(false);
        }
    }

    /// <summary>Opens a family of the project, changes it and loads it back.</summary>
    private static void Edit(Document project, string name, Action<Document> change, bool overwrite)
    {
        var editor = project.EditFamily(SymbolOf(project, name).Family);
        try
        {
            Change(editor, () => change(editor));
            editor.LoadFamily(project, new LoadOptions(overwrite));
        }
        finally
        {
            editor.Close(false);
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

    private static string Reload(Document project, string name, string text, bool overwrite)
    {
        var added = $"Added with {text}";
        Edit(project, name, editor =>
        {
            var manager = editor.FamilyManager;
            manager.CurrentType = manager.Types.Cast<FamilyType>().First(t => t.Name == TypeName);
            manager.Set(manager.get_Parameter(TextId), Json(text, 0));
            // A second change, which shows that the family was loaded even when the text stays.
            manager.NewType(added);
        }, overwrite);
        var symbol = SymbolOf(project, name);
        var arrived = symbol.Family.GetFamilySymbolIds().Any(id => project.GetElement(id).Name == added);
        return $"{Shown(symbol.get_Parameter(TextId)?.AsString())}; family was reloaded: {arrived}";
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
            .First(s => s.Family.Name == family && s.Name == TypeName);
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
