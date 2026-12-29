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
        var userFile = app.SharedParametersFilename;
        var file = Path.Combine(Path.GetTempPath(), $"SystemBrowserPlus-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(file, "");
            app.SharedParametersFilename = file;
            using var options = new ExternalDefinitionCreationOptions(Name, SpecTypeId.String.MultilineText) { GUID = Id, Visible = false };
            var definition = (ExternalDefinition)app.OpenSharedParameterFile().Groups.Create("SystemBrowser+").Definitions.Create(options);
            return manager.AddParameter(definition, GroupTypeId.Data, false);
        }
        finally
        {
            try
            {
                app.SharedParametersFilename = userFile;
                File.Delete(file);
            }
            catch (Exception ex)
            {
                DebugLog.Write("EmbeddedSymbol", $"Shared parameter file \"{userFile}\" not put back: {ex.Message}");
            }
        }
    }
}
