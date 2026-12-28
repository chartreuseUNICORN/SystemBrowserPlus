using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SbPlus.Core.Layout;
using SbPlus.Core.Serialization;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.App;
using SbPlus.Revit.Settings;
using SbPlus.Revit.UI.Controls;
using Color = Microsoft.Msagl.Drawing.Color;

namespace SbPlus.Revit.UI;

/// <summary>What the symbol window asks the user in a window of its own.</summary>
public interface ISymbolEditorDialogs
{
    /// <summary>Full path of a picture, or null when the user cancels.</summary>
    string? PickPicture();

    /// <summary>True saves, false drops the changes, null stays.</summary>
    bool? AskToSave(string question);
}

/// <summary>
/// Shows a <see cref="SymbolSession"/> in the symbol window. The session holds the symbol and its rules;
/// this holds what is only of the window: the tool, what is selected and pictures loaded for the screen.
/// </summary>
public sealed partial class SymbolEditorViewModel : ObservableObject
{
    private const string AllTypes = "All types";
    private const string ObjectStyle = "Object style";
    private const string OwnColor = "Own color";
    private const int QuickPreviewSide = 512;

    /// <summary>As Revit's PipeSystemType and DuctSystemType spell them.</summary>
    private static readonly string[] CommonSystems =
    [
        "SupplyHydronic", "ReturnHydronic", "DomesticColdWater", "DomesticHotWater", "Sanitary", "Vent",
        "FireProtectWet", "FireProtectDry", "FireProtectPreaction", "FireProtectOther", "OtherPipe",
        "SupplyAir", "ReturnAir", "ExhaustAir", "OtherAir",
    ];

    private readonly SettingsStore _settings;
    private readonly IFamilySource? _source;
    private readonly ISymbolEditorDialogs _dialogs;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private SymbolSession _session = null!; // set by the first Start, in the constructor

    public SymbolEditorViewModel(SettingsStore settings, IFamilySource? families, ISymbolEditorDialogs dialogs)
    {
        _settings = settings;
        _source = families;
        _dialogs = dialogs;
        _optionsTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        _optionsTimer.Tick += (_, _) =>
        {
            // The full size takes a moment, so not while the slider is still being dragged.
            if (Mouse.LeftButton == MouseButtonState.Released) CommitOptions();
        };

        SymbolNames = settings.Symbols.CustomNames;
        Families = families?.Families ?? [];
        foreach (var system in CommonSystems) Systems.Add(new PortSystem(system));

        var selected = families?.Selected;
        var links = settings.Symbols.Links;
        if (selected is { } component && Families.Contains(component.Family))
        {
            // A type with a link of its own is edited by itself, else a change here would not reach the component.
            var ownLink = links.Find(component.Family, component.Type)?.Type is not null;
            ReadFamily(component.Family, component.Type, ownLink);
        }

        var linked = selected is { } s ? links.Find(s.Family, s.Type)?.Symbol : null;
        var first = SymbolNames.FirstOrDefault(n => n.Equals(linked, StringComparison.OrdinalIgnoreCase)) ?? SymbolNames.FirstOrDefault();
        if (first is null || !Start(session => session.Open(first), first)) Start(session => session.NewBlank());
    }

    // --- Which symbol

    [ObservableProperty] private IReadOnlyList<string> _symbolNames = [];

    /// <summary>The open symbol as it is called on disk, or null when it is new.</summary>
    private string? _openName;

    /// <summary>What the three lists show. For a moment after a click this is ahead of what is open.</summary>
    private string? _shownSymbol, _shownFamily, _shownType;

    public string? SelectedSymbol
    {
        get => _shownSymbol;
        set
        {
            if (value is null || value == _shownSymbol) return;
            _shownSymbol = value;
            PickLater(() => Start(session => session.Open(value), value));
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
        _shownSymbol = _shownFamily = _shownType = null;
        Raise();
        SetShown();
        Raise();

        void Raise()
        {
            OnPropertyChanged(nameof(SelectedSymbol));
            OnPropertyChanged(nameof(SelectedFamily));
            OnPropertyChanged(nameof(SelectedType));
        }
    }

    private void SetShown()
    {
        _shownSymbol = _openName;
        _shownFamily = _familyName;
        _shownType = _thisTypeOnly && _family?.Type is { } type ? type : AllTypes;
    }

    public string Title => $"Symbol editor: {_session.Name}";

    /// <summary>What was typed. The session may tidy it, which must not happen under the cursor.</summary>
    private string _nameText = "";

    public string Name
    {
        get => _nameText;
        set
        {
            if (value == _nameText) return;
            _nameText = value;
            Do(() => _session.Name = value);
        }
    }

    /// <summary>Whether the list on the left offers the built-in symbols to copy.</summary>
    [ObservableProperty] private bool _isPickingBuiltIn;

    [ObservableProperty] private IReadOnlyList<string> _builtInNames = [];

    [ObservableProperty] private string? _selectedBuiltIn;

    [RelayCommand]
    private void NewBlank() => Start(session => session.NewBlank());

    [RelayCommand]
    private void NewFromPicture()
    {
        if (LoadPicture() is not { } loaded) return;
        Start(session => session.NewFromPicture(loaded.Name, loaded.Picture, loaded.IsJpeg));
    }

    [RelayCommand]
    private void PickBuiltIn()
    {
        var catalog = _settings.Symbols;
        BuiltInNames = catalog.Names
            .Where(n => !catalog.CustomNames.Contains(n, StringComparer.OrdinalIgnoreCase) && catalog.Get(n) is not null)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        SelectedBuiltIn = null;
        IsPickingBuiltIn = true;
    }

    [RelayCommand]
    private void CancelBuiltIn() => IsPickingBuiltIn = false;

    [RelayCommand]
    private void CopyBuiltIn()
    {
        if (SelectedBuiltIn is { } name && Start(session => session.Open(name))) IsPickingBuiltIn = false;
    }

    /// <summary>Replaces the open symbol, after asking about unsaved changes. False when the user stays or it fails.</summary>
    /// <param name="name">The symbol on disk that is opened, if any.</param>
    private bool Start(Action<SymbolSession> open, string? name = null)
    {
        if (!ConfirmLeave()) return false;

        // A new session, because the last save changed the catalog.
        var session = new SymbolSession(_settings.SymbolFolder, _settings.Symbols);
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
        _files.Clear();
        SelectedPort = -1;
        Tool = EditTool.Select;
        SetSessionFamily();
        return true;
    }

    /// <summary>Asks about unsaved changes. False when the user wants to stay.</summary>
    public bool ConfirmLeave()
    {
        if (_session is null) return true;
        if (InputRefused) return false;
        CommitOptions();
        if (!_session.IsDirty) return true;
        return _dialogs.AskToSave($"Save the changes to {_session.Name}?") switch
        {
            true => TrySave(),
            false => true,
            null => false,
        };
    }

    // --- Changes

    /// <summary>Why the last action failed, or null.</summary>
    [ObservableProperty] private string? _message;

    /// <summary>
    /// Whether the click or key that is being handled ended typing with a value that was refused. Whatever else it
    /// was meant to do, such as saving, then waits, so that the user sees the message. The window clears this.
    /// </summary>
    public bool InputRefused { get; set; }

    /// <summary>Tells about an error nobody expected. The symbol stays as it is.</summary>
    public void ShowUnexpected(Exception ex)
    {
        DebugLog.Write("SymbolEditor", $"Unexpected: {ex}");
        Message = $"Something went wrong, but the symbol is still here. {ex.Message}";
    }

    /// <summary>Why the symbol cannot be saved, or null.</summary>
    public string? Problem => _session.Problem;

    /// <summary>What saving does that the user may not expect, or null.</summary>
    public string? Notice => _session.Notice;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Do(_session.Undo);
    private bool CanUndo() => _session.CanUndo || _pendingOptions is not null;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Do(_session.Redo);
    private bool CanRedo() => _session.CanRedo;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => TrySave();
    private bool CanSave() => Problem is null;

    private bool TrySave()
    {
        if (InputRefused) return false;
        CommitOptions();
        if (Problem is not null)
        {
            Message = null; // The footer shows the problem already.
            return false;
        }

        try
        {
            using (Busy())
            {
                Directory.CreateDirectory(_settings.SymbolFolder);
                _session.Save(PictureFile.WritePng);
                _files.Clear();
                _settings.ReloadSymbols();
            }
        }
        catch (Exception ex) // Whatever went wrong, the user's work must stay in the window.
        {
            DebugLog.Write("SymbolEditor", $"Save failed: {ex}");
            Refresh();
            Message = Problem is null ? $"Not saved: {ex.Message}" : null; // The footer shows a problem by itself.
            return false;
        }

        Message = null;
        _openName = _session.Name;
        _savedLinks = _session.LinkedPorts;
        SymbolNames = _settings.Symbols.CustomNames;
        Refresh();
        ShowSelected();
        return true;
    }

    /// <summary>Runs a change on the session and shows its message when it refuses.</summary>
    private void Do(Action change)
    {
        if (InputRefused)
        {
            _dispatcher.BeginInvoke(Refresh); // a check box, say, already shows the change
            return;
        }

        CommitOptions();
        Message = null;
        try
        {
            change();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Message = ex.Message;
            InputRefused = true;
            // Puts back what the fields showed, once the field that caused this is done with its change.
            _dispatcher.BeginInvoke(Refresh);
        }
    }

    private static bool IsExpected(Exception ex) =>
        ex is FormatException or JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException;

    private static BusyCursor Busy() => new();

    private sealed class BusyCursor : IDisposable
    {
        public BusyCursor() => Mouse.OverrideCursor = Cursors.Wait;
        public void Dispose() => Mouse.OverrideCursor = null;
    }

    /// <summary>Shows the session as it is now.</summary>
    private void Refresh()
    {
        var glyph = _session.Glyph;
        if (_session.Name.Trim() != _nameText.Trim()) _nameText = _session.Name;
        if (SelectedPort >= glyph.Ports.Count) SelectedPort = -1;

        while (Ports.Count > glyph.Ports.Count) Ports.RemoveAt(Ports.Count - 1);
        while (Ports.Count < glyph.Ports.Count) Ports.Add(new PortItemViewModel(this, Ports.Count));
        foreach (var system in (_session.Family?.Connectors.Select(c => c.System) ?? []).Concat(glyph.Ports.Select(p => p.System)))
        {
            // Entries are only added: a list that loses its selected one shows nothing.
            if (system is not null && !Systems.Contains(new PortSystem(system))) Systems.Add(new PortSystem(system));
        }

        PortChoice[] choices = [new(null), .. glyph.Ports.Where(p => p.Name is not null).Select(p => new PortChoice(p.Name))];
        if (!choices.SequenceEqual(PortChoices)) PortChoices = choices;

        SetShown();
        ShowDrawing();
        OnPropertyChanged(string.Empty); // all properties
        // After the lists they choose from.
        var links = _session.LinkedPorts;
        for (var i = 0; i < Ports.Count; i++)
            Ports[i].Update(glyph.Ports[i], ConnectorOf(glyph.Ports[i].Name) >= 0);
        for (var i = 0; i < Connectors.Count; i++)
            Connectors[i].Update(i < links.Count ? links[i] : null);

        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    // --- The drawing

    [ObservableProperty] private SymbolDrawing? _drawing;

    /// <summary>Pictures that symbol files name, kept while the symbol is open.</summary>
    private readonly Dictionary<string, ImageSource?> _files = [];
    private readonly ConditionalWeakTable<PixelImage, BitmapSource> _bitmaps = new();

    private void ShowDrawing()
    {
        var glyph = _session.Glyph;
        ImageSource? picture = _quickPreview ?? (_session.Picture is { } own ? _bitmaps.GetValue(own, PictureFile.ToBitmap) : null);
        if (Tool == EditTool.PickColor && Original is { } original)
        {
            picture = _bitmaps.GetValue(original, PictureFile.ToBitmap);
            glyph = glyph with { Images = glyph.Images.Select(i => i with { Recolor = false }).ToList() };
        }
        else if (Options is { } options)
        {
            glyph = glyph with { Images = glyph.Images.Select(i => i with { Recolor = options.Recolor }).ToList() };
        }

        var images = glyph.Images.Select(i => picture ?? (i.File is { } file ? FromFile(file) : null)).ToList();
        Drawing = new SymbolDrawing(glyph, images,
            ToColor(EffectiveOutline, Color.Black), ToColor(EffectiveFill, Color.White));
    }

    private ImageSource? FromFile(string file)
    {
        if (!_files.TryGetValue(file, out var image)) _files[file] = image = GlyphDrawing.LoadImage(file);
        return image;
    }

    private static Color ToColor(string? hex, Color otherwise) =>
        MsaglGraphAdapter.TryParseColorHex(hex, out var r, out var g, out var b) ? new Color(r, g, b) : otherwise;

    // --- Size and colors

    [ObservableProperty] private bool _keepProportions = true;

    public string Width
    {
        get => SizeText(_session.Glyph.Width);
        set => SetSize(value, Width, width => _session.Resize(width, _session.Glyph.Height, KeepProportions));
    }

    public string Height
    {
        get => SizeText(_session.Glyph.Height);
        set => SetSize(value, Height, height => _session.Resize(_session.Glyph.Width, height, KeepProportions));
    }

    private static string SizeText(double value) => NumberText.Of(Math.Round(value, 2)) ?? "";

    private void SetSize(string text, string shown, Action<double> resize)
    {
        if (text.Trim() == shown) return;
        Do(() =>
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || !(value > 0) || double.IsInfinity(value))
                throw new FormatException("Enter a number above 0.");
            resize(value);
        });
    }

    public IReadOnlyList<string> ColorChoices { get; } = [ObjectStyle, OwnColor];

    private string EffectiveOutline => _session.Glyph.OutlineColor ?? _session.Family?.OutlineColor ?? "#000000";
    private string EffectiveFill => _session.Glyph.FillColor ?? _session.Family?.FillColor ?? "#FFFFFF";

    public bool HasOwnOutline => _session.Glyph.OutlineColor is not null;
    public bool HasOwnFill => _session.Glyph.FillColor is not null;

    public string? OutlineChoice
    {
        get => HasOwnOutline ? OwnColor : ObjectStyle;
        set
        {
            if (value is null || value == OutlineChoice) return;
            // Starts with the color it had, to change from there.
            Do(() => _session.SetColors(value == OwnColor ? EffectiveOutline : null, _session.Glyph.FillColor));
        }
    }

    public string? FillChoice
    {
        get => HasOwnFill ? OwnColor : ObjectStyle;
        set
        {
            if (value is null || value == FillChoice) return;
            Do(() => _session.SetColors(_session.Glyph.OutlineColor, value == OwnColor ? EffectiveFill : null));
        }
    }

    public string OutlineText
    {
        get => EffectiveOutline;
        set { if (value.Trim() != OutlineText) Do(() => _session.SetColors(CheckColor(value), _session.Glyph.FillColor)); }
    }

    public string FillText
    {
        get => EffectiveFill;
        set { if (value.Trim() != FillText) Do(() => _session.SetColors(_session.Glyph.OutlineColor, CheckColor(value))); }
    }

    private static string CheckColor(string text) => Regex.IsMatch(text.Trim(), "^#[0-9A-Fa-f]{6}$")
        ? text.Trim().ToUpperInvariant()
        : throw new FormatException("Enter a color such as #1A2B3C.");

    public bool CanRotate
    {
        get => _session.Glyph.CanRotate;
        set { if (value != CanRotate) Do(() => _session.SetCanRotate(value)); }
    }

    // --- Picture

    private readonly ConditionalWeakTable<PixelImage, PixelImage> _reduced = new();
    private readonly DispatcherTimer _optionsTimer;

    /// <summary>Options that show as a quick preview and are not in the session yet.</summary>
    private PictureOptions? _pendingOptions;
    private BitmapSource? _quickPreview;
    private bool _isPreviewing;

    private PixelImage? Original => _session.OriginalPicture;

    private PictureOptions? Options => _pendingOptions ?? _session.PictureOptions;

    public bool HasPicture => Options is not null;

    public bool IsPictureSmall =>
        _session.Picture is { } picture && Math.Max(picture.Width, picture.Height) < PictureImport.SmallSide;

    public string SmallPictureText =>
        $"This picture is smaller than {PictureImport.SmallSide} pixels and will look blurred when zoomed in.";

    public bool RemoveBackground
    {
        get => Options?.RemoveBackground == true;
        set => SetOptions(o => o with { RemoveBackground = value });
    }

    public double Tolerance
    {
        get => Options?.Tolerance ?? 0;
        set => SetOptions(o => o with { Tolerance = value });
    }

    public string ToleranceText => $"{Math.Round(Tolerance * 100)}%";

    public string BackgroundText => Options?.Background ?? "From the corners";

    public bool HasPickedColor => Options?.Background is not null;

    public bool Recolor
    {
        get => Options?.Recolor == true;
        set => SetOptions(o => o with { Recolor = value });
    }

    public bool KeepColors
    {
        get => Options?.Recolor == false;
        set => SetOptions(o => o with { Recolor = !value });
    }

    [RelayCommand]
    private void UseCorners() => SetOptions(o => o with { Background = null });

    [RelayCommand]
    private void ReplacePicture()
    {
        if (LoadPicture() is not { } loaded) return;
        Do(() =>
        {
            using (Busy()) _session.ReplacePicture(loaded.Picture, loaded.IsJpeg);
        });
    }

    /// <summary>Takes the background color from the picture at a point of the symbol.</summary>
    public void PickColorAt(double x, double y)
    {
        if (Original is not { } picture || _session.Glyph.Images is not [var image, ..]) return;

        // The picture is drawn centred with its proportions kept.
        var scale = Math.Min(image.Width / picture.Width, image.Height / picture.Height);
        var column = (int)Math.Floor((x - image.X) / scale + picture.Width / 2.0);
        var row = (int)Math.Floor((y - image.Y) / scale + picture.Height / 2.0);
        if (column < 0 || column >= picture.Width || row < 0 || row >= picture.Height) return;

        var at = (row * picture.Width + column) * 4;
        var color = $"#{picture.Bgra[at + 2]:X2}{picture.Bgra[at + 1]:X2}{picture.Bgra[at]:X2}";
        SetTool(EditTool.Select);
        SetOptions(o => o with { RemoveBackground = true, Background = color });
    }

    private void SetOptions(Func<PictureOptions, PictureOptions> change)
    {
        if (Options is not { } now) return;
        var options = change(now);
        if (options == now) return;
        _pendingOptions = options;
        _optionsTimer.Stop();
        _optionsTimer.Start();
        ShowQuickPreview();
        OnPropertyChanged(string.Empty);
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Puts the options that are still a preview into the session, as one change.</summary>
    private void CommitOptions()
    {
        _optionsTimer.Stop();
        if (_pendingOptions is not { } options) return;
        _pendingOptions = null;
        _quickPreview = null;
        try
        {
            if (options != _session.PictureOptions) _session.SetPictureOptions(options);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Message = ex.Message;
        }

        Refresh();
    }

    /// <summary>Shows the pending options on a small copy of the picture, worked out beside the window's own thread.</summary>
    private async void ShowQuickPreview()
    {
        if (_isPreviewing) return; // the loop below picks up the latest options
        _isPreviewing = true;
        try
        {
            while (_pendingOptions is { } options && Original is { } original)
            {
                var preview = await Task.Run(() => PictureFile.ToBitmap(PictureImport.Apply(
                    _reduced.GetValue(original, o => PictureFile.Reduce(o, QuickPreviewSide)), options)));
                if (_pendingOptions is null) break; // the full size is there already
                _quickPreview = preview;
                ShowDrawing();
                if (_pendingOptions == options) break;
            }
        }
        catch (Exception ex) // The full size reports what is wrong.
        {
            DebugLog.Write("SymbolEditor", $"Preview failed: {ex}");
        }
        finally
        {
            _isPreviewing = false;
        }
    }

    private (string Name, PixelImage Picture, bool IsJpeg)? LoadPicture()
    {
        if (_dialogs.PickPicture() is not { } path) return null;
        try
        {
            using (Busy())
            {
                var (picture, isJpeg) = PictureFile.Read(path);
                return (Path.GetFileNameWithoutExtension(path), picture, isJpeg);
            }
        }
        catch (Exception ex) // Damaged files make the Windows decoders throw almost anything.
        {
            DebugLog.Write("SymbolEditor", $"Picture {path}: {ex}");
            Message = $"{Path.GetFileName(path)} could not be read. {ex.Message}";
            return null;
        }
    }

    // --- Tools and edge ports

    [ObservableProperty] private EditTool _tool;

    partial void OnToolChanged(EditTool value) => ShowDrawing();

    public bool IsSelectTool => Tool == EditTool.Select;
    public bool IsPortTool => Tool == EditTool.Port;
    public bool IsPickColorTool => Tool == EditTool.PickColor;

    public string Hint => Tool switch
    {
        EditTool.Port => "Click anywhere on or in the symbol. Esc ends.",
        EditTool.PickColor => "Click the background color in the picture. Esc cancels.",
        _ => "Drag an edge port to move it. Delete removes it.",
    };

    [RelayCommand]
    private void SetTool(EditTool tool)
    {
        // A second click on Pick color switches it off.
        Tool = tool == EditTool.PickColor && Tool == tool ? EditTool.Select : tool;
        // Always, because a click on a toggle button changes it even when the tool stays.
        OnPropertyChanged(nameof(IsSelectTool));
        OnPropertyChanged(nameof(IsPortTool));
        OnPropertyChanged(nameof(IsPickColorTool));
        OnPropertyChanged(nameof(Hint));
    }

    /// <summary>What Esc does. False when there was nothing to leave.</summary>
    public bool Escape()
    {
        if (IsPickingBuiltIn) IsPickingBuiltIn = false;
        else if (Tool != EditTool.Select) SetTool(EditTool.Select);
        else if (SelectedPort >= 0) SelectedPort = -1;
        else return false;
        return true;
    }

    public ObservableCollection<PortItemViewModel> Ports { get; } = [];
    public ObservableCollection<PortSystem> Systems { get; } = [new(null)];
    public IReadOnlyList<Side> Sides { get; } = [Side.Left, Side.Right, Side.Top, Side.Bottom];
    public IReadOnlyList<PortFlow> Flows { get; } = [PortFlow.Any, PortFlow.In, PortFlow.Out];

    /// <summary>Position of the selected port, or -1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedPortItem), nameof(HasSelectedPort))]
    private int _selectedPort = -1;

    public PortItemViewModel? SelectedPortItem => SelectedPort >= 0 && SelectedPort < Ports.Count ? Ports[SelectedPort] : null;
    public bool HasSelectedPort => SelectedPortItem is not null;

    public (double X, double Y, Side Side) Snap(double x, double y, double reach) => _session.Snap(x, y, reach);

    public void AddPort(double x, double y, double reach) => Do(() =>
    {
        var place = _session.Snap(x, y, reach);
        SelectedPort = _session.AddPort(place.X, place.Y, place.Side);
    });

    public void MovePort(int port, double x, double y) => Do(() => _session.MovePort(port, x, y));

    public void EditPort(int port, GlyphPort value) => Do(() => _session.EditPort(port, value));

    [RelayCommand]
    private void RemovePort()
    {
        if (SelectedPort < 0) return;
        var port = SelectedPort;
        SelectedPort = -1;
        Do(() => _session.RemovePort(port));
    }

    // --- Family and its connectors

    private FamilyDetails? _family;
    private string? _familyName;
    private bool _thisTypeOnly;
    /// <summary>The links as they are on disk, to know whether another family can be picked without loss.</summary>
    private IReadOnlyList<string?> _savedLinks = [];

    public IReadOnlyList<string> Families { get; }
    public bool HasFamilies => Families.Count > 0;

    /// <summary>Why there is nothing to link, or null.</summary>
    public string? NoConnectorsText =>
        _source is null ? "Open a project to link the connectors of its families to this symbol."
        : !HasFamilies ? "This project has no families with connectors."
        : _familyName is null ? "Pick a family to link its connectors to this symbol."
        : _family is null ? $"The connectors of {_familyName} could not be read."
        : _family.Connectors.Count == 0 ? $"{_familyName} has no connectors."
        : null;

    public bool HasConnectors => NoConnectorsText is null;

    public string? SelectedFamily
    {
        get => _shownFamily;
        set
        {
            if (value is null || value == _shownFamily) return;
            _shownFamily = value;
            PickLater(() => PickFamily(value, null));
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
            PickLater(() => PickFamily(_familyName, value == AllTypes ? null : value));
        }
    }

    public ObservableCollection<ConnectorItemViewModel> Connectors { get; } = [];
    [ObservableProperty] private IReadOnlyList<PortChoice> _portChoices = [new(null)];

    /// <summary>Position of the selected connector, or -1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectorHint))]
    private int _selectedConnector = -1;

    public string ConnectorHint
    {
        get
        {
            if (SelectedConnector < 0 || SelectedConnector >= Connectors.Count) return "No connector selected";
            var number = Connectors[SelectedConnector].Number;
            return _session.LinkedPorts[SelectedConnector] is { } port
                ? $"Selected: connector {number}, linked to {port}"
                : $"Selected: connector {number}, not linked";
        }
    }

    /// <summary>The connector linked to a port, or -1.</summary>
    public int ConnectorOf(string? port)
    {
        var links = _session.LinkedPorts;
        for (var i = 0; i < links.Count && port is not null; i++)
        {
            if (port.Equals(links[i], StringComparison.OrdinalIgnoreCase)) return i;
        }

        return -1;
    }

    public void Link(int connector, string? port)
    {
        SelectedConnector = connector;
        Do(() => _session.Link(connector, port));
    }

    /// <summary>Links the selected connector to a port; without one, selects the connector of the port.</summary>
    public void ClickPortToLink(int port)
    {
        var name = _session.Glyph.Ports[port].Name;
        if (SelectedConnector < 0) SelectedConnector = ConnectorOf(name);
        else if (name is not null) Link(SelectedConnector, name);
    }

    [RelayCommand]
    private void LinkByRule() => Do(_session.LinkByRule);

    [RelayCommand]
    private void ClearLinks() => Do(_session.ClearLinks);

    private void PickFamily(string? family, string? type)
    {
        if (family is null || !ConfirmLinks()) return;
        Message = null;
        ReadFamily(family, type, type is not null);
        SetSessionFamily();
    }

    /// <summary>Links belong to one family, so changed ones are saved or dropped before another is picked.</summary>
    private bool ConfirmLinks()
    {
        CommitOptions();
        if (!_session.IsDirty || _savedLinks.SequenceEqual(_session.LinkedPorts)) return true;
        switch (_dialogs.AskToSave($"Save {_session.Name} with the changed links of {_familyName}? No drops only the changes to the links."))
        {
            case true:
                return TrySave();
            case false:
                _session.DropLinkChanges();
                return true;
            default:
                return false;
        }
    }

    private void ReadFamily(string family, string? type, bool thisTypeOnly)
    {
        using (Busy()) _family = _source!.Read(family, type);
        _familyName = family;
        _thisTypeOnly = thisTypeOnly && _family is not null;
        Types = [AllTypes, .. _family?.Types ?? []];
    }

    private void SetSessionFamily()
    {
        // Emptied first, because the session may tell about the change before this is done.
        SelectedConnector = -1;
        Connectors.Clear();
        _session.SetFamily(_family, _thisTypeOnly);
        _savedLinks = _session.LinkedPorts;
        foreach (var connector in _family?.Connectors ?? [])
            Connectors.Add(new ConnectorItemViewModel(this, Connectors.Count, connector));
        Refresh();
    }

    // --- Footer

    /// <summary>The open tab: 0 for the symbol, 1 for the connectors.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    private int _tab;

    public string Status
    {
        get
        {
            if (Tab == 0) return Count(Ports.Count, "edge port");
            if (_family is null) return "";
            var linked = _session.LinkedPorts.Count(p => p is not null);
            return $"{linked} of {Count(Connectors.Count, "connector")} linked \u00B7 used by {Count(_family.PlacedCount, "placed component")}";
        }
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
