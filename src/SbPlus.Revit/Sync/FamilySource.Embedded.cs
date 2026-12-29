using Autodesk.Revit.DB;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

/// <summary>Symbols inside families (experimental). The only part of this class that changes the model.</summary>
internal sealed partial class FamilySource
{
    public string? ReadEmbedded(string family, string? type) => Guard(() =>
        Find(family) is { } found
            ? TypesOf(found).Where(t => type is null || t.Name.Equals(type, StringComparison.OrdinalIgnoreCase))
                .Select(EmbeddedSymbolParameter.Read).FirstOrDefault(t => t is not null)
            : null, $"symbol in {family}");

    public (int Types, string? Warning) Embed(string family, Func<string, string?> textFor)
    {
        var app = uidoc.Application.Application;
        int count;
        try
        {
            count = EmbedIn(family, textFor);
        }
        catch (Exception ex)
        {
            DebugLog.Write("FamilySource", $"Symbol not saved to {family}: {ex}");
            throw new InvalidOperationException($"{ex.Message} {EmbeddedSymbolParameter.RestoreUserFile(app)}".TrimEnd(), ex);
        }

        return (count, EmbeddedSymbolParameter.RestoreUserFile(app));
    }

    private int EmbedIn(string family, Func<string, string?> textFor)
    {
        var found = Only(family);
        if (_doc.IsReadOnly || _doc.IsModifiable) throw new InvalidOperationException("The project cannot be changed now.");
        if (found.IsInPlace || !found.IsEditable) throw new InvalidOperationException($"Revit does not let {family} be edited.");

        var types = TypesOf(found);
        if (types.Any(t => EmbeddedSymbolChecker.Check(EmbeddedSymbolParameter.Read(t)).State == EmbeddedSymbolState.TooNew))
            throw new InvalidOperationException($"{family} carries a symbol made with a newer version of SystemBrowser+. Update the add-in to change it.");

        var texts = types.Select(t => (t.Name, Text: textFor(t.Name))).Where(t => t.Text is not null).ToDictionary(t => t.Name, t => t.Text!);
        if (texts.Count == 0) throw new InvalidOperationException($"{family} has no symbol to save.");

        using var quiet = new DialogSilencer(uidoc.Application);
        var editor = _doc.EditFamily(found);
        try
        {
            return Load(editor, texts);
        }
        finally
        {
            // Must not hide whether the symbol was saved.
            Guard(() => editor.Close(false), $"end of editing {family}");
        }
    }

    /// <summary>The family with this name. Links go by name alone, so with two it is not clear which one is meant.</summary>
    private Family Only(string name)
    {
        using var collector = new FilteredElementCollector(_doc);
        var families = collector.OfClass(typeof(Family)).Cast<Family>()
            .Where(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return families.Count switch
        {
            0 => throw new InvalidOperationException($"{name} is not in the project any more."),
            1 => families[0],
            _ => throw new InvalidOperationException(
                $"The project has {families.Count} families named {name} ({string.Join(", ", families.Select(f => f.FamilyCategory?.Name ?? "no category"))}). Rename one of them first."),
        };
    }

    /// <summary>Puts the texts into the open family and loads it into the project.</summary>
    private int Load(Document editor, Dictionary<string, string> texts)
    {
        // The changes to the project undo together. Without Assimilate they are taken back.
        using var group = new TransactionGroup(_doc, "Save symbol to family");
        group.Start();
        try
        {
            Change(editor, () => SetInFamily(editor, texts));

            // The family's own values must not replace those of the project's types, so its text goes there separately.
            var loaded = editor.LoadFamily(_doc, new KeepProjectValues()) ?? throw new InvalidOperationException("Revit did not load the family.");
            Change(_doc, () =>
            {
                foreach (var type in TypesOf(loaded))
                {
                    if (!texts.TryGetValue(type.Name, out var text)) continue;
                    var parameter = type.get_Parameter(EmbeddedSymbolParameter.Id)
                        ?? throw new InvalidOperationException("The family came back without the parameter.");
                    if (parameter.AsString() != text) parameter.Set(text);
                }
            });

            var kept = TypesOf(loaded).Where(t => texts.ContainsKey(t.Name)).ToList();
            if (kept.Any(t => EmbeddedSymbolParameter.Read(t) is not { } text || !EmbeddedSymbol.Same(text, texts[t.Name])))
                throw new InvalidOperationException("Revit did not keep the whole text.");

            group.Assimilate();
            DebugLog.Write("FamilySource", $"Symbol saved to {kept.Count} type(s), longest text {texts.Values.Max(t => t.Length)}");
            return kept.Count;
        }
        catch
        {
            if (group.HasStarted() && !group.HasEnded()) group.RollBack();
            throw;
        }
    }

    /// <summary>So that the family also carries the symbol when it is saved as a file.</summary>
    private void SetInFamily(Document editor, Dictionary<string, string> texts)
    {
        var parameter = EmbeddedSymbolParameter.AddTo(editor, uidoc.Application.Application);
        var manager = editor.FamilyManager;
        var named = manager.Types.Cast<FamilyType>().Where(t => !string.IsNullOrWhiteSpace(t.Name)).ToList();
        if (named.Count == 0)
        {
            // A family without types gets one in the project, named after the family. A value needs a type to be set.
            var only = texts.First();
            manager.CurrentType = manager.NewType(only.Key);
            manager.Set(parameter, only.Value);
            return;
        }

        var current = manager.CurrentType;
        foreach (var type in named)
        {
            if (!texts.TryGetValue(type.Name, out var text)) continue;
            manager.CurrentType = type;
            manager.Set(parameter, text);
        }

        if (current is not null) manager.CurrentType = current;
    }

    private static void Change(Document document, Action change)
    {
        using var transaction = new Transaction(document, "Save symbol to family");
        transaction.Start();
        change();
        if (transaction.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit did not accept the change.");
    }

    private sealed class KeepProjectValues : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = false;
            return true;
        }

        /// <summary>Families nested in this one stay as the project has them.</summary>
        public bool OnSharedFamilyFound(
            Family sharedFamily, bool familyInUse, out Autodesk.Revit.DB.FamilySource source, out bool overwriteParameterValues)
        {
            source = Autodesk.Revit.DB.FamilySource.Project;
            overwriteParameterValues = false;
            return true;
        }
    }
}
