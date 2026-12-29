using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SbPlus.Core.Layout;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.UI.Controls;
using Color = Microsoft.Msagl.Drawing.Color;

namespace SbPlus.Revit.UI;

/// <summary>
/// Which family is picked and which symbol is open. The user goes from the family to its symbol; the
/// library of symbols is for work without a project and for symbols that no family has.
/// </summary>
public sealed partial class SymbolEditorViewModel
{
    private const string AllTypes = "All types";

    /// <summary>Command parameter for a new symbol that is for no family.</summary>
    public const string ForLibrary = "Library";

    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

    private List<FamilyItemViewModel> _families = [];

    /// <summary>Whether the family could not be read. It can still be given a symbol.</summary>
    private bool _isUnreadable;

    /// <summary>The open symbol as it is called on disk, or null when it is new.</summary>
    private string? _openName;

    /// <summary>What the lists show. For a moment after a click this is ahead of what is open.</summary>
    private FamilyItemViewModel? _shownFamily;
    private string? _shownSymbol, _shownType;
    private SymbolChoice? _shownChoice;

    private FamilyLinks Links => _settings.Symbols.Links;

    // --- The list on the left

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFamilies))]
    private bool _showsLibrary;

    public bool ShowsFamilies => !ShowsLibrary;

    [RelayCommand]
    private void ShowList(string list)
    {
        ShowsLibrary = list == ForLibrary;
        // Always, because a click on a toggle button changes it even when the list stays.
        OnPropertyChanged(nameof(ShowsLibrary));
        OnPropertyChanged(nameof(ShowsFamilies));
    }

    [ObservableProperty] private string _familySearch = "";

    partial void OnFamilySearchChanged(string value) => FilterFamilies();

    /// <summary>The families that match the search.</summary>
    [ObservableProperty] private IReadOnlyList<FamilyItemViewModel> _shownFamilies = [];

    /// <summary>Why the list of families is empty, or null.</summary>
    public string? NoFamiliesText =>
        _source is null ? "Open a project to see its families here. The library has the symbols made before."
        : _families.Count == 0 ? "This project has no families with connectors."
        : ShownFamilies.Count == 0 ? "No family has this in its name."
        : null;

    [ObservableProperty] private IReadOnlyList<string> _symbolNames = [];

    /// <param name="also">A family to list even when it has no connectors.</param>
    private void ListFamilies(string? also)
    {
        var names = (_source?.Families ?? []).ToList();
        if (_source is not null && also is not null && !names.Contains(also, IgnoreCase))
        {
            names.Add(also);
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
        }

        _families = names.Select(n => new FamilyItemViewModel(n)).ToList();
        UpdateFamilies();
        FilterFamilies();
    }

    private void FilterFamilies()
    {
        var words = FamilySearch.Split([' '], StringSplitOptions.RemoveEmptyEntries);
        ShownFamilies = _families.Where(f => words.All(w => f.Name.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToList();
        OnPropertyChanged(nameof(NoFamiliesText));
        OnPropertyChanged(nameof(SelectedFamily));
    }

    /// <summary>Shows under each family the symbol it has now.</summary>
    private void UpdateFamilies()
    {
        var links = Links.Families.ToLookup(l => l.Family, IgnoreCase);
        foreach (var family in _families)
        {
            var own = links[family.Name].ToList();
            var types = own.Count(l => l.Type is not null);
            family.Symbol = (own.FirstOrDefault(l => l.Type is null)?.Symbol ?? "Automatic")
                + (types == 0 ? "" : $" \u00B7 {Count(types, "type")} with another");
        }
    }

    // --- What is open

    private void OpenFirst((string Family, string? Type)? open)
    {
        var pick = open ?? _source?.Selected;
        if (pick is { } component && _families.FirstOrDefault(f => IgnoreCase.Equals(f.Name, component.Family)) is { } family)
        {
            // A type with a link of its own is edited by itself, else a change here would not reach the component.
            var ownLink = Links.Find(family.Name, component.Type)?.Type is not null;
            OpenFamily(family.Name, component.Type, ownLink);
        }
        else if (_families.Count > 0)
        {
            ShowEmpty("Pick a family on the left to see, change or draw its symbol.");
        }
        else
        {
            ShowsLibrary = true;
            var first = SymbolNames.FirstOrDefault();
            if (first is null || !Begin(session => session.Open(first), first)) Begin(session => session.NewBlank());
        }
    }

    /// <summary>Opens the symbol of a family, or shows that it has none. Does not ask about unsaved changes.</summary>
    /// <param name="thisTypeOnly">Whether to edit the symbol of this type alone.</param>
    private void OpenFamily(string family, string? type, bool thisTypeOnly)
    {
        Message = null;
        _savedToFamily = null;
        using (Busy()) _family = _source!.Read(family, type);
        _isUnreadable = _family is null;
        _family ??= new FamilyDetails(family, type, type is null ? [] : [type], [], 0);
        _familyName = family;
        // The connectors can come from another type, when this one is not placed.
        if (thisTypeOnly && type is not null) _family = _family with { Type = type };
        _thisTypeOnly = thisTypeOnly && _family.Type is not null;
        Types = [AllTypes, .. _family.Types];

        var symbol = Links.Find(family, _thisTypeOnly ? _family.Type : null)?.Symbol;
        ReadCarried();
        if (symbol is null && _carried is { } carried)
        {
            ShowEmpty($"{WhoText} carries its symbol, {carried.Name}, inside the family. It is drawn in every project that has this family.");
            ShowCarried(carried);
        }
        else if (symbol is null)
        {
            var drawn = _drawnSymbol?.Invoke(family, _thisTypeOnly ? _family.Type : null);
            var glyph = drawn is null ? null : _settings.Symbols.Get(drawn.Symbol);
            ShowEmpty($"{WhoText} has no symbol of its own. " + (drawn, glyph) switch
            {
                ({ IsFolded: true }, null) => "In the open drawing it is part of its line, until it gets one.",
                ({ IsFolded: true }, _) => $"In the open drawing it is part of its line, until it gets one. You can start from this one: {drawn.Symbol}.",
                (not null, not null) => $"In the open drawing it gets this one automatically: {drawn.Symbol}.",
                _ => "It gets one automatically, by the component rules in the settings and what it is.",
            }, glyph is null ? null : drawn?.Symbol);
        }
        else if (SymbolNames.FirstOrDefault(n => IgnoreCase.Equals(n, symbol)) is { } own)
        {
            if (!Begin(session => session.Open(own), own)) ShowEmpty($"{own}, the symbol of {WhoText}, could not be opened.");
        }
        else if (_settings.Symbols.Problems.FirstOrDefault(p => p.StartsWith($"{symbol}.json: ", StringComparison.OrdinalIgnoreCase)) is { } mistake)
        {
            ShowEmpty($"{WhoText} has the symbol {symbol}, but its file cannot be used. {mistake}");
        }
        else
        {
            ShowEmpty(IgnoreCase.Equals(symbol, nameof(SymbolKind.Plain)) ? $"{WhoText} is set to have no symbol."
                : _settings.Symbols.Contains(symbol) ? $"{WhoText} has the built-in symbol {symbol}. Copy it to make changes."
                : $"{WhoText} has the symbol {symbol}, which is not in the symbol folder.",
                _settings.Symbols.Get(symbol) is null ? null : symbol);
        }
    }

    /// <summary>The picked family, or its type when only that is edited.</summary>
    private string WhoText => _thisTypeOnly ? $"{_familyName}, type {_family?.Type}," : _familyName ?? "";

    /// <summary>What to tell in place of a drawing, or null when a symbol is open. There is a session either way.</summary>
    [ObservableProperty] private string? _emptyText;

    public bool IsEmpty => EmptyText is not null;
    public bool HasSymbol => !IsEmpty;
    public bool HasPickedFamily => _familyName is not null;
    public string? FamilyName => _familyName;
    public bool HasLibrary => SymbolNames.Count > 0;

    /// <summary>The symbol the family has without one of its own, or null. Shown in place of an open one.</summary>
    private string? _shownBuiltIn;

    public SymbolDrawing? ShownDrawing { get; private set; }
    public bool HasShownSymbol => ShownDrawing is not null;

    /// <summary>Starts a symbol for the family from the one it has now.</summary>
    [RelayCommand]
    private void CopyShown()
    {
        if (_carried is { } carried && _shownBuiltIn is null) StartFromCarried(carried);
        else if (_shownBuiltIn is { } name) StartCopy(name, _familyName);
    }

    /// <param name="symbol">What the family is drawn with all the same.</param>
    private void ShowEmpty(string text, string? symbol = null)
    {
        var message = Message; // why a symbol could not be opened
        Begin(session => session.NewBlank(), emptyText: text);
        _shownBuiltIn = symbol;
        ShownDrawing = symbol is null ? null : DrawingOf(symbol);
        OnPropertyChanged(nameof(ShownDrawing));
        OnPropertyChanged(nameof(HasShownSymbol));
        Message = message;
    }

    /// <summary>Puts another symbol in the window. False, with a message and nothing changed, when it cannot be opened.</summary>
    /// <param name="name">The symbol on disk that is opened, if any.</param>
    private bool Begin(
        Action<SymbolSession> open, string? name = null, string? emptyText = null, bool leaveFamily = false, SymbolCatalog? catalog = null)
    {
        // A new session, because the last save changed the catalog.
        var session = new SymbolSession(_settings.SymbolFolder, catalog ?? _settings.Symbols);
        Message = null;
        try
        {
            using (Busy()) open(session);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Message = ex.Message;
            return false;
        }

        if (_session is not null) _session.Changed -= Refresh;
        _session = session;
        _session.Changed += Refresh;
        _openName = name;
        _shownBuiltIn = null;
        _removed = null;
        _files.Clear();
        IsDragging = false;
        IsPicking = false;
        EmptyText = emptyText;
        if (leaveFamily)
        {
            (_family, _familyName, _thisTypeOnly, _isUnreadable) = (null, null, false, false);
            Types = [AllTypes];
            ReadCarried();
        }

        SelectedPort = -1;
        Select([]);
        SetTool(EditTool.Select);
        SetSessionFamily();
        ViewReset?.Invoke();
        return true;
    }

    /// <summary>Opens a symbol for the picked family, or for no family, after asking about unsaved changes.</summary>
    private bool Start(Action<SymbolSession> open, string? name, bool forFamily, SymbolCatalog? catalog = null)
    {
        if (!ConfirmLeave() || !Begin(open, name, leaveFamily: !forFamily, catalog: catalog)) return false;
        if (_family is not null) Do(_session.AssignFamily);
        ShowSelected();
        return true;
    }

    // --- Another choice in one of the lists

    public FamilyItemViewModel? SelectedFamily
    {
        get => _shownFamily;
        set
        {
            if (value is null || value == _shownFamily) return;
            _shownFamily = value;
            PickLater(() =>
            {
                if (ConfirmLeave()) OpenFamily(value.Name, null, thisTypeOnly: false);
            });
        }
    }

    public IReadOnlyList<string> Types { get; private set; } = [AllTypes];

    public string? SelectedType
    {
        get => _shownType;
        set
        {
            if (value is null || value == _shownType) return;
            _shownType = value;
            PickLater(() =>
            {
                if (_familyName is { } family && ConfirmLeave())
                    OpenFamily(family, value == AllTypes ? null : value, thisTypeOnly: value != AllTypes);
            });
        }
    }

    /// <summary>Every symbol the family can have.</summary>
    [ObservableProperty] private IReadOnlyList<SymbolChoice> _choices = [];

    public SymbolChoice? SelectedChoice
    {
        get => _shownChoice;
        set
        {
            if (value is null || value == _shownChoice) return;
            _shownChoice = value;
            PickLater(() =>
            {
                if (value.Name is { } name) Start(session => session.Open(name), name, forFamily: _familyName is not null);
                else MakeAutomatic();
            });
        }
    }

    /// <summary>The symbol that is picked in the library.</summary>
    public string? SelectedSymbol
    {
        get => _shownSymbol;
        set
        {
            if (value is null || value == _shownSymbol) return;
            _shownSymbol = value;
            PickLater(() => Start(session => session.Open(value), value, forFamily: false));
        }
    }

    /// <summary>Acts on a click in a list later, because it can ask a question and the list is still handling the click.</summary>
    private void PickLater(Action pick)
    {
        var refused = InputRefused; // the click also ended typing in a field
        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (!refused) pick();
                Refresh();
            }
            finally
            {
                ShowSelected();
            }
        });
    }

    /// <summary>
    /// Has the lists show what is open, also after the user stayed or it could not be opened.
    /// Through null, because a list ignores a value that it was given before.
    /// </summary>
    private void ShowSelected()
    {
        ListChoices();
        _shownFamily = null;
        _shownChoice = null;
        _shownSymbol = _shownType = null;
        Raise();
        SetShown();
        Raise();

        void Raise()
        {
            OnPropertyChanged(nameof(SelectedFamily));
            OnPropertyChanged(nameof(SelectedType));
            OnPropertyChanged(nameof(SelectedChoice));
            OnPropertyChanged(nameof(SelectedSymbol));
        }
    }

    private void SetShown()
    {
        _shownFamily = _families.FirstOrDefault(f => f.Name == _familyName);
        _shownType = _thisTypeOnly && _family?.Type is { } type ? type : AllTypes;
        _shownSymbol = _openName;
        _shownChoice = CurrentChoice();
    }

    private SymbolChoice? CurrentChoice()
    {
        if (!IsEmpty)
        {
            return _openName is not null && IgnoreCase.Equals(_session.Name, _openName)
                ? new SymbolChoice(_openName, _openName)
                : new SymbolChoice(_session.Name, $"{_session.Name} (new)");
        }

        if (_familyName is null) return null;
        return Links.Find(_familyName, _thisTypeOnly ? _family?.Type : null)?.Symbol is { } symbol
            ? new SymbolChoice(symbol, _settings.Symbols.Contains(symbol) ? $"{symbol} (built-in)" : $"{symbol} (missing)")
            : Automatic;
    }

    private SymbolChoice Automatic => new(null,
        _thisTypeOnly && _familyName is not null && Links.Find(_familyName, null) is not null ? "Same as all types" : "Automatic");

    private void ListChoices()
    {
        var choices = SymbolNames.Select(n => new SymbolChoice(n, n)).ToList();
        if (_familyName is not null) choices.Insert(0, Automatic);
        if (CurrentChoice() is { } current && !choices.Contains(current)) choices.Add(current);
        if (!choices.SequenceEqual(Choices)) Choices = choices;
    }

    /// <summary>Which other families the open symbol belongs to, or null.</summary>
    public string? SharedText
    {
        get
        {
            if (IsEmpty || _openName is null) return null;
            var others = Links.Families.Where(l => IgnoreCase.Equals(l.Symbol, _openName) && !IgnoreCase.Equals(l.Family, _familyName))
                .Select(l => l.Family).Distinct(IgnoreCase).ToList();
            if (others.Count == 0) return null;
            var names = string.Join(", ", others.Take(3)) + (others.Count > 3 ? $" and {others.Count - 3} more" : "");
            return _familyName is null
                ? $"Used by {names}."
                : $"Also used by {names}, so changes show there too. To change only {_familyName}, give this symbol another name.";
        }
    }

    // --- Automatic

    /// <summary>The link that was just taken away, until something else is opened or saved.</summary>
    private FamilyLink? _removed;

    /// <summary>
    /// The link that undo puts back now, or null. That opens another symbol, so not while there is work on this one,
    /// also undone work that redo can bring back.
    /// </summary>
    private FamilyLink? Restorable =>
        _session is { CanUndo: false, CanRedo: false, IsDirty: false } && _pendingOptions is null ? _removed : null;

    private void UndoAutomatic(FamilyLink removed)
    {
        try
        {
            using (Busy())
            {
                SymbolSession.RestoreAssignment(_settings.SymbolFolder, removed);
                _settings.ReloadSymbols();
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            DebugLog.Write("SymbolEditor", $"Assignment not restored: {ex}");
            Message = ex.Message;
            return;
        }

        SymbolNames = _settings.Symbols.CustomNames;
        UpdateFamilies();
        OpenFamily(removed.Family, removed.Type, removed.Type is not null);
        Refresh();
        ShowSelected();
    }

    /// <summary>Takes the symbol away from the family, or from its type, after asking.</summary>
    private void MakeAutomatic()
    {
        if (_familyName is not { } family) return;
        var type = _thisTypeOnly ? _family?.Type : null;
        var link = Links.Families.FirstOrDefault(l => IgnoreCase.Equals(l.Family, family) && IgnoreCase.Equals(l.Type, type));
        if (link is null && !_session.IsDirty) return;

        var stays = _openName is null ? "" : $" {_openName} stays in the library.";
        if (!_dialogs.Confirm($"Take {link?.Symbol ?? _session.Name} away from {WhoText.TrimEnd(',')}? It then gets its symbol automatically.{stays}")
            || !ConfirmLeave()) return;
        FamilyLink? removed;
        try
        {
            using (Busy())
            {
                removed = SymbolSession.RemoveAssignment(_settings.SymbolFolder, family, type);
                _settings.ReloadSymbols();
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            DebugLog.Write("SymbolEditor", $"Assignment not removed: {ex}");
            Message = ex.Message;
            return;
        }

        SymbolNames = _settings.Symbols.CustomNames;
        UpdateFamilies();
        OpenFamily(family, type, _thisTypeOnly);
        _removed = removed;
        UndoCommand.NotifyCanExecuteChanged();
    }

    // --- New symbols. They are for the picked family, unless the command says that they are for the library.

    [RelayCommand]
    private void NewBlank(string? scope)
    {
        var family = FamilyFor(scope);
        Start(session => session.NewBlank(family), null, family is not null);
    }

    [RelayCommand]
    private void NewFromPicture(string? scope)
    {
        var family = FamilyFor(scope);
        if (LoadPicture() is not { } loaded) return;
        Start(session => session.NewFromPicture(family ?? loaded.Name, loaded.Picture, loaded.IsJpeg), null, family is not null);
    }

    private string? FamilyFor(string? scope) => scope == ForLibrary ? null : _familyName;

    // --- The page to pick a symbol to copy or to use

    [ObservableProperty]
    private bool _isPicking;

    private bool _picksBuiltIn;
    private string? _pickerScope;

    public string PickerTitle => _picksBuiltIn ? "Copy a built-in symbol" : $"Use an existing symbol for {_familyName}";
    public string PickerButton => _picksBuiltIn ? "Copy" : "Use";

    [ObservableProperty] private IReadOnlyList<string> _pickerNames = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptPickCommand))]
    private string? _selectedPick;

    [ObservableProperty] private SymbolDrawing? _pickerDrawing;

    partial void OnSelectedPickChanged(string? value)
    {
        PickerDrawing = value is null ? null : DrawingOf(value);
    }

    private SymbolDrawing? DrawingOf(string symbol) =>
        _settings.Symbols.Get(symbol) is { } glyph ? DrawingOf(glyph) : null;

    private SymbolDrawing DrawingOf(SymbolGlyph glyph) =>
        new(glyph, glyph.Images.Select(i => i.File is { } file ? GlyphDrawing.LoadImage(file) : null).ToList(),
            ToColor(glyph.OutlineColor ?? _family?.OutlineColor, Color.Black), ToColor(glyph.FillColor ?? _family?.FillColor, Color.White));

    [RelayCommand]
    private void PickBuiltIn(string? scope)
    {
        var catalog = _settings.Symbols;
        ShowPicker(true, scope, catalog.Names
            .Where(n => !catalog.CustomNames.Contains(n, IgnoreCase) && catalog.Get(n) is not null).OrderBy(n => n, IgnoreCase).ToList());
    }

    [RelayCommand]
    private void PickExisting() => ShowPicker(false, null, SymbolNames);

    private void ShowPicker(bool builtIn, string? scope, IReadOnlyList<string> names)
    {
        (_picksBuiltIn, _pickerScope) = (builtIn, scope);
        PickerNames = names;
        SelectedPick = names.FirstOrDefault(n => IgnoreCase.Equals(n, _shownBuiltIn)) ?? names.FirstOrDefault();
        IsPicking = true;
        OnPropertyChanged(nameof(PickerTitle));
        OnPropertyChanged(nameof(PickerButton));
    }

    [RelayCommand]
    private void CancelPick() => IsPicking = false;

    [RelayCommand(CanExecute = nameof(CanAcceptPick))]
    private void AcceptPick()
    {
        if (SelectedPick is not { } name) return;
        if (!_picksBuiltIn)
        {
            Start(session => session.Open(name), name, forFamily: true);
            return;
        }

        StartCopy(name, FamilyFor(_pickerScope));
    }

    private void StartCopy(string builtIn, string? family) =>
        Start(session => session.Open(builtIn, copyName: family), null, family is not null);

    private bool CanAcceptPick() => SelectedPick is not null;
}
