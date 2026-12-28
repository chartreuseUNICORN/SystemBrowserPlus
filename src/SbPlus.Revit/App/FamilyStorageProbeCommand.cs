using System.IO;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;

namespace SbPlus.Revit.App;

/// <summary>
/// Diagnostic for <c>docs/design/embedded-symbols.md</c>: what happens to data stored on a family when it is
/// loaded, reloaded, edited and copied. Works in new documents that are closed without saving and in a temporary
/// folder that is deleted, so no open model changes. Run it with <c>rvtharness reload-run probe-family-storage</c>.
/// </summary>
[Transaction(TransactionMode.Manual)]
public class FamilyStorageProbeCommand : IExternalCommand
{
    private const string Text = "Text", FromEvent = "written by the event", EventFamily = "ProbeEvent";

    /// <summary>A schema of its own, so that the probe can never clash with the real one.</summary>
    private static readonly Guid SchemaId = new("5d0a5b0e-6f0c-4c39-9d0b-3b8d4f6f7a11");

    private readonly List<string> _report = [];
    private readonly List<string> _loading = [];
    private readonly List<string> _eventWrites = [];
    private Application _app = null!;
    private Schema _schema = null!;
    private string _folder = "", _template = "";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        _app = commandData.Application.Application;
        if (FindTemplate() is not { } template)
        {
            message = $"No generic model family template in \"{_app.FamilyTemplatePath}\".";
            return Result.Failed;
        }

        _template = template;
        _schema = Schema.Lookup(SchemaId) ?? BuildSchema();
        _folder = Path.Combine(Path.GetTempPath(), $"SbPlusStorageProbe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        _report.Add($"Revit {_app.VersionNumber} {_app.VersionBuild}");

        _app.FamilyLoadingIntoDocument += OnLoading;
        _app.FamilyLoadedIntoDocument += OnLoaded;
        try
        {
            Probe();
        }
        finally
        {
            _app.FamilyLoadingIntoDocument -= OnLoading;
            _app.FamilyLoadedIntoDocument -= OnLoaded;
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
        var file = Path.Combine(logs, $"FamilyStorageProbe_{_app.VersionNumber}.txt");
        File.WriteAllText(file, result);
        TaskDialog.Show("Family storage probe", $"{result}\n\nSaved to {file}");
        return Result.Succeeded;
    }

    private void Probe()
    {
        var project = _app.NewProjectDocument(UnitSystem.Imperial);
        try
        {
            Step("1 Data in the .rfa is readable on the project family after a first load", () =>
            {
                Load(project, SaveFamily("ProbeFile", "from file", 1));
                return Read(Find(project, "ProbeFile"));
            });
            Step("2 That data is readable in the Family Editor when opened from the project", () =>
                ReadInEditor(project, "ProbeFile"));
            Step("3 Data written in the project is readable in the Family Editor", () =>
            {
                Load(project, SaveFamily("ProbeProject", null, 1));
                Write(project, "ProbeProject", "from project");
                return ReadInEditor(project, "ProbeProject");
            });
            Step("4 Data written in the project survives a reload of a changed file without data", () =>
            {
                var before = Find(project, "ProbeProject")?.UniqueId;
                Load(project, SaveFamily("ProbeProject", null, 2));
                var after = Find(project, "ProbeProject");
                return $"{Read(after)}; same element: {after?.UniqueId == before}";
            });
            Step("5 Both have data: which one is there after a reload", () =>
            {
                Load(project, SaveFamily("ProbeBoth", "file, first version", 1));
                Write(project, "ProbeBoth", "from project");
                Load(project, SaveFamily("ProbeBoth", "file, second version", 2));
                return Read(Find(project, "ProbeBoth"));
            });
            Step("6 The event after loading may write to the project", () =>
            {
                Load(project, SaveFamily(EventFamily, null, 1));
                return $"{string.Join("; ", _eventWrites)}; read back: {Read(Find(project, EventFamily))}";
            });
            Step("7 Data follows a family type that is copied to another project", () =>
            {
                Write(project, "ProbeFile", "to be copied");
                return Copy(project, "ProbeFile");
            });
            _report.Add("8 Data seen in the family document by the event before loading:");
            _report.AddRange(_loading.Select(line => $"    {line}"));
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

    private void OnLoading(object? sender, FamilyLoadingIntoDocumentEventArgs e)
    {
        var source = _app.Documents.Cast<Document>().FirstOrDefault(d =>
            d.IsFamilyDocument && Path.GetFileNameWithoutExtension(d.Title).Equals(e.FamilyName, StringComparison.OrdinalIgnoreCase));
        _loading.Add($"{e.FamilyName}: {(source is null ? "its document is not open" : Read(source.OwnerFamily))}");
    }

    private void OnLoaded(object? sender, FamilyLoadedIntoDocumentEventArgs e)
    {
        if (e.FamilyName != EventFamily) return;
        try
        {
            var id = e.NewFamilyId == ElementId.InvalidElementId ? e.OriginalFamilyId : e.NewFamilyId;
            var family = e.Document.GetElement(id);
            if (e.Document.IsModifiable)
            {
                using var part = new SubTransaction(e.Document);
                part.Start();
                Write(family, FromEvent);
                part.Commit();
                _eventWrites.Add("wrote inside the open transaction");
            }
            else
            {
                Change(e.Document, () => Write(family, FromEvent));
                _eventWrites.Add("wrote in a transaction of its own");
            }
        }
        catch (Exception ex)
        {
            _eventWrites.Add($"could not write, {ex.GetType().Name}: {ex.Message}");
        }
    }

    private string? FindTemplate() => Directory.Exists(_app.FamilyTemplatePath)
        ? Directory.GetFiles(_app.FamilyTemplatePath, "*Generic Model.rft", SearchOption.AllDirectories)
            .OrderBy(f => f.Length).FirstOrDefault()
        : null;

    private static Schema BuildSchema()
    {
        using var builder = new SchemaBuilder(SchemaId);
        builder.SetSchemaName("SbPlusFamilyStorageProbe");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(Text, typeof(string));
        return builder.Finish();
    }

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
                if (text is not null) Write(family.OwnerFamily, text);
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

    private static void Load(Document project, string path)
    {
        var loaded = false;
        Change(project, () => loaded = project.LoadFamily(path, new Overwrite(), out _));
        if (!loaded) throw new InvalidOperationException($"{Path.GetFileName(path)} was not loaded");
    }

    private string ReadInEditor(Document project, string family)
    {
        var editor = project.EditFamily(Find(project, family));
        try
        {
            return Read(editor.OwnerFamily);
        }
        finally
        {
            editor.Close(false);
        }
    }

    private string Copy(Document project, string name)
    {
        var other = _app.NewProjectDocument(UnitSystem.Imperial);
        try
        {
            var type = Find(project, name)!.GetFamilySymbolIds().First();
            using var options = new CopyPasteOptions();
            Change(other, () => ElementTransformUtils.CopyElements(project, [type], other, Transform.Identity, options));
            return Read(Find(other, name));
        }
        finally
        {
            other.Close(false);
        }
    }

    private static Family? Find(Document document, string name)
    {
        using var families = new FilteredElementCollector(document);
        return families.OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == name);
    }

    private string Read(Element? element)
    {
        if (element is null) return "no such family";
        using var entity = element.GetEntity(_schema);
        return entity.IsValid() ? $"yes, \"{entity.Get<string>(Text)}\"" : "no data";
    }

    private void Write(Document project, string family, string text) =>
        Change(project, () => Write(Find(project, family)!, text));

    private void Write(Element element, string text)
    {
        using var entity = new Entity(_schema);
        entity.Set(Text, text);
        element.SetEntity(entity);
    }

    private static void Change(Document document, Action change)
    {
        using var transaction = new Transaction(document, "Family storage probe");
        transaction.Start();
        change();
        if (transaction.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit did not keep the change");
    }

    private sealed class Overwrite : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) => overwriteParameterValues = true;

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            return overwriteParameterValues = true;
        }
    }
}
