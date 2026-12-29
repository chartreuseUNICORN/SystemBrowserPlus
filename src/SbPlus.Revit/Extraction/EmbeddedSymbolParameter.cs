using System.IO;
using Autodesk.Revit.DB;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace SbPlus.Revit.Extraction;

/// <summary>The hidden type parameter in which a family carries its <see cref="EmbeddedSymbol"/>.</summary>
internal static class EmbeddedSymbolParameter
{
    /// <summary>
    /// For the evaluation only. A shared parameter can never change its id or how it shows, so a release needs a new
    /// id and the name SBPlus_Symbol, and does not read families made with this one.
    /// </summary>
    public static readonly Guid Id = new("b5f1c1b4-0b0e-4f43-9d0a-6a1f3d0c7e52");

    private const string Name = "SBPlus_Symbol_Trial";

    /// <summary>The text a family type carries, or null.</summary>
    public static string? Read(FamilySymbol type)
    {
        try
        {
            return type.get_Parameter(Id)?.AsString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
        }
        catch (Exception ex)
        {
            // The component then gets its symbol as if the family had none.
            DebugLog.Write("EmbeddedSymbol", $"Symbol of {type.Id} not read: {ex.Message}");
            return null;
        }
    }

    /// <summary>The parameter in an open family, added when it is not there. Needs an open transaction.</summary>
    public static FamilyParameter AddTo(Document family, Application app)
    {
        var manager = family.FamilyManager;
        if (manager.get_Parameter(Id) is { } known) return known;

        // Revit only takes a shared parameter from a file, and which file is a setting of the user.
        RestoreUserFile(app);
        var userFile = _borrowed?.User ?? app.SharedParametersFilename;
        var file = Path.Combine(Path.GetTempPath(), $"SystemBrowserPlus-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(file, "");
            _borrowed = (file, userFile);
            app.SharedParametersFilename = file;
            using var options = new ExternalDefinitionCreationOptions(Name, SpecTypeId.String.MultilineText) { GUID = Id, Visible = false };
            var definition = (ExternalDefinition)app.OpenSharedParameterFile().Groups.Create("SystemBrowser+").Definitions.Create(options);
            return manager.AddParameter(definition, GroupTypeId.Data, false);
        }
        finally
        {
            RestoreUserFile(app);
        }
    }

    /// <summary>The temporary file that Revit points at and the user's own, until that one is back.</summary>
    private static (string Temporary, string User)? _borrowed;

    /// <summary>Puts the user's shared parameter file back, if that is still to be done. Never throws.</summary>
    /// <returns>What the user has to do when Revit refuses, or null.</returns>
    public static string? RestoreUserFile(Application app)
    {
        if (_borrowed is not { } borrowed) return null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                // Another file by now is the user's choice.
                if (string.Equals(app.SharedParametersFilename, borrowed.Temporary, StringComparison.OrdinalIgnoreCase))
                    app.SharedParametersFilename = borrowed.User;
                _borrowed = null;
                break;
            }
            catch (Exception ex)
            {
                DebugLog.Write("EmbeddedSymbol", $"Shared parameter file \"{borrowed.User}\" not put back, attempt {attempt}: {ex.Message}");
            }
        }

        if (_borrowed is not null)
        {
            var own = string.IsNullOrEmpty(borrowed.User) ? "It named no file before." : $"Set it back to {borrowed.User}.";
            return $"Revit still uses a temporary shared parameter file. Go to Manage > Shared Parameters. {own}";
        }

        try
        {
            File.Delete(borrowed.Temporary);
        }
        catch (Exception ex)
        {
            DebugLog.Write("EmbeddedSymbol", $"{borrowed.Temporary} not deleted: {ex.Message}"); // Only a small file that stays behind.
        }

        return null;
    }
}
