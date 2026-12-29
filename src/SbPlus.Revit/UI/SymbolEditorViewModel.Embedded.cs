using CommunityToolkit.Mvvm.Input;
using SbPlus.Core.Model;
using SbPlus.Core.Symbols;
using SbPlus.Revit.App;

namespace SbPlus.Revit.UI;

/// <summary>
/// Symbols inside families (experimental, <see cref="Core.Settings.UserSettings.UseFamilySymbols"/>): showing the one a
/// family carries, and putting the open one into its family. With the setting off, nothing here does anything.
/// </summary>
public sealed partial class SymbolEditorViewModel
{
    /// <summary>The symbol the picked family, or its type, carries now, and its text. Null when there is none that can be used.</summary>
    private EmbeddedSymbol? _carried;
    private string? _carriedText;

    /// <summary>Said in the footer after a save into the family, until the next change.</summary>
    private string? _savedToFamily;

    public bool UsesFamilySymbols => _settings.Current.UseFamilySymbols;

    /// <summary>Whether a family of the project changed while the window was open.</summary>
    public bool HasChangedFamilies { get; private set; }

    private void ReadCarried()
    {
        (_carried, _carriedText) = (null, null);
        if (!UsesFamilySymbols || _familyName is not { } family) return;
        _carriedText = _source?.ReadEmbedded(family, _thisTypeOnly ? _family?.Type : null);
        var check = EmbeddedSymbolChecker.Check(_carriedText);
        _carried = check.Symbol;
        if (check.Problems.Count > 0) DebugLog.Write("SymbolEditor", $"Symbol in {family}: {string.Join("; ", check.Problems)}");
    }

    private void ShowCarried(EmbeddedSymbol carried)
    {
        ShownDrawing = DrawingOf(carried.Glyph);
        OnPropertyChanged(nameof(ShownDrawing));
        OnPropertyChanged(nameof(HasShownSymbol));
    }

    /// <summary>Starts a symbol in the user's folder from the one the family carries, with its links.</summary>
    private void StartFromCarried(EmbeddedSymbol carried)
    {
        if (_familyName is not { } family) return;
        var catalog = _settings.Symbols.WithEmbedded([(family, null, _carriedText)], out var name);
        if (name is null || !Start(session => session.Open(name, copyName: carried.Name), null, forFamily: true, catalog)) return;

        var links = carried.LinkFor(family, null);
        var connectors = _session.Family?.Connectors ?? [];
        for (var i = 0; i < connectors.Count; i++)
        {
            var c = connectors[i];
            var end = new EdgeEndpoint { ConnectorId = c.Id, LocalOrigin = c.Origin, LocalNormal = c.Direction };
            if (links.PortFor(end, c.System, _session.Glyph) is { } port && !_session.LinkedPorts.Contains(port)) _session.Link(i, port);
        }
    }

    /// <summary>The drawing goes by what the family carries, so saving to the folder alone would seem to do nothing.</summary>
    private string? CarriedNotice
    {
        get
        {
            if (_carriedText is null || _familyName is null) return null;
            return !_session.IsDirty && IsCarried() ? null
                : $"{_familyName} carries another version of its symbol, which drawings use. Save to family replaces it.";
        }
    }

    /// <summary>Whether the family carries exactly what the folder has for it.</summary>
    private bool IsCarried()
    {
        try
        {
            return _settings.Symbols.EmbeddedTextFor(_settings.SymbolFolder, _familyName!, _thisTypeOnly ? _family?.Type : null) is { } text
                && EmbeddedSymbol.Same(text, _carriedText!);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return false; // Such as a symbol with a picture, which a family cannot carry.
        }
    }

    /// <summary>Saves, then puts what the folder has for each type of the family into the family.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveToFamily))]
    private void SaveToFamily()
    {
        if (InputRefused || _familyName is not { } family || _source is null) return;
        if (!_dialogs.Confirm(
                $"This is a trial. It adds a test parameter to {family} that stays in the family, and a released version of "
                + "SystemBrowser+ will not read the symbol saved in it. Use only copies of families, in a test project.\n\n"
                + $"Save the symbol to {family} in this project?")
            || !TrySave()) return;
        string? warning = null;
        try
        {
            using (Busy())
            {
                (var count, warning) = _source.Embed(family, type => _settings.Symbols.EmbeddedTextFor(_settings.SymbolFolder, family, type));
                HasChangedFamilies = true;
                _savedToFamily = $"Saved to {family}, {Count(count, "type")}";
            }

            Message = warning;
        }
        catch (Exception ex) // The symbol itself is saved, and the project is as it was.
        {
            DebugLog.Write("SymbolEditor", $"Save to family failed: {ex}");
            Message = $"Saved to your symbol folder, but not to the family. {ex.Message}";
        }

        ReadCarried();
        Refresh();
    }

    private bool CanSaveToFamily() => UsesFamilySymbols && _source is not null && _familyName is not null && CanSave();
}
