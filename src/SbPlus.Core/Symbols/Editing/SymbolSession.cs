using System.Text.Json;
using System.Text.RegularExpressions;
using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// Everything the symbol window edits, without the window: the symbol, its connection points and the
/// links of one family. Every change can be undone. The window shows this and calls it, and decides nothing.
/// </summary>
public sealed partial class SymbolSession
{
    private const double MaxSide = 90, MaxSize = 2000;

    /// <summary>What undo goes back to. The applied picture is not kept: it can be 64 MB and is quick to make again.</summary>
    private sealed record State(string Name, SymbolGlyph Glyph)
    {
        /// <summary>The picture as imported. It is then the first image of the glyph.</summary>
        public PixelImage? Source { get; init; }
        public PictureOptions? Options { get; init; }
        /// <summary>The lines and texts of <see cref="Glyph"/> as the user edits them.</summary>
        public SketchDrawing Drawing { get; init; } = SketchDrawing.Read(Glyph);

        /// <summary>
        /// What was done to the family links, in order. Saving does the same to the links that are on disk by
        /// then, so that what others changed meanwhile is kept.
        /// </summary>
        public IReadOnlyList<LinkChange> Links { get; init; } = [];

        public bool IsLike(State? other) =>
            other is not null && this with { Links = [] } == other with { Links = [] } && Links.SequenceEqual(other.Links);
    }

    private abstract record LinkChange;

    /// <summary>A connection point got another name or, with null, was removed: every family that uses the symbol follows.</summary>
    private sealed record PortChange(string Port, string? NewName) : LinkChange;

    /// <summary>The user gave a family this symbol, and changed nothing about its connectors.</summary>
    /// <param name="Type">The type the link is for, or null for all types.</param>
    /// <param name="Seen">The links before it.</param>
    private record Assignment(FamilyDetails Family, string? Type, IReadOnlyList<ConnectorLink> Seen) : LinkChange;

    /// <summary>The user linked one connector, unlinked it (no port), or cleared all links (no connector).</summary>
    private sealed record UserLink(
        FamilyDetails Family, string? Type, int? Connector, string? Port, IReadOnlyList<ConnectorLink> Seen) : Assignment(Family, Type, Seen);

    private readonly string _folder;
    private readonly SymbolCatalog _catalog;
    private readonly Stack<State> _undo = new();
    private readonly Stack<State> _redo = new();

    private State _state;
    private State? _unchanged;
    private bool _naming;

    /// <summary>File name, without extension, of the symbol that was opened or last saved; null for a new one.</summary>
    private string? _opened;
    /// <summary>What the file of the opened symbol said when it was read or written here; null for a new symbol.</summary>
    private string? _fileText;
    /// <summary>The links as they were on disk when the symbol was opened or saved.</summary>
    private FamilyLinks _links;
    private bool _linksHaveComments;
    private (string? Problem, bool IsKnown) _problem;

    /// <summary>Picture files of the saved symbol, which it may overwrite.</summary>
    private IReadOnlyList<string> _ownPictures = [];
    private (PixelImage Source, PictureOptions Options, PixelImage Applied)? _applied;

    public SymbolSession(string folder, SymbolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(catalog);
        _folder = folder;
        _catalog = catalog;
        _links = LinksOnDisk();
        _state = _unchanged = Blank("Symbol");
    }

    /// <summary>Raised after every change, undo included.</summary>
    public event Action? Changed;

    /// <summary>Name the symbol is saved under, without extension.</summary>
    public string Name
    {
        get => _state.Name;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            // Typing a name is one change.
            Change(_state with { Name = value }, naming: true);
        }
    }

    /// <summary>The symbol as it would be saved now; pictures point at a file on disk only once saved.</summary>
    public SymbolGlyph Glyph
    {
        get
        {
            if (_state.Source is null) return _state.Glyph;
            var file = _state.IsLike(_unchanged) && _opened is not null ? PathOf(_opened + ".png") : _state.Name + ".png";
            return _state.Glyph with { Images = [_state.Glyph.Images[0] with { File = file }] };
        }
    }

    /// <summary>The imported picture with its options applied, for the preview; null for line art or a picture already on disk.</summary>
    public PixelImage? Picture => _state.Source is null ? null : Applied(_state.Source, _state.Options!);
    /// <summary>The picture as it was imported, or null when there is no <see cref="Picture"/>.</summary>
    public PixelImage? OriginalPicture => _state.Source;
    public PictureOptions? PictureOptions => _state.Options;

    public bool IsDirty => !_state.IsLike(_unchanged);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    // --- Starting points. Each one replaces the symbol, clears undo and is not itself a change to save, except a copy or a picture.
    /// <summary>Opens one of the user's symbols, or a built-in one as a copy under a free name.</summary>
    /// <param name="copyName">What the copy is named after, else the built-in symbol.</param>
    /// <exception cref="FormatException">The symbol does not exist, has no drawing to start from, or its file has a mistake.</exception>
    /// <exception cref="JsonException">Its file is not valid JSON.</exception>
    public void Open(string name, string? copyName = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (NameProblem(name) is null && File.Exists(PathOf(name + ".json")))
        {
            // From the file, which may be newer than the catalog.
            var text = File.ReadAllText(PathOf(name + ".json"));
            StartNew(new State(name, WithNamedPorts(SymbolFile.Parse(text, _folder))), opened: name, isChange: false, text);
            return;
        }

        var builtIn = _catalog.Get(name) ?? throw new FormatException($"There is no drawing named \"{name}\" to start from.");
        StartNew(new State(FreeName(copyName ?? name), WithNamedPorts(builtIn with { OneLinePerPort = true })), opened: null, isChange: true);
    }

    /// <summary>A plain frame of 90 by 60 under a free name.</summary>
    public void NewBlank(string? name = null) => StartNew(Blank(name ?? "Symbol"), opened: null, isChange: false);

    /// <summary>A new symbol from a picture. The longest side becomes 90; suggested options are applied.</summary>
    public void NewFromPicture(string name, PixelImage picture, bool isJpeg)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(picture);
        // Pictures stay upright; the user can let the symbol turn.
        var empty = new SymbolGlyph { Width = MaxSide, Height = MaxSide, Paths = [], OneLinePerPort = true, CanRotate = false };
        StartNew(WithPicture(new State(FreeName(name), empty), picture, isJpeg), opened: null, isChange: true);
    }

    // --- Symbol
    /// <summary>Puts a picture in place of the drawing, keeping connection points at the same relative place.</summary>
    public void ReplacePicture(PixelImage picture, bool isJpeg)
    {
        ArgumentNullException.ThrowIfNull(picture);
        Change(WithPicture(_state, picture, isJpeg));
    }

    /// <summary>Does nothing when there is no imported picture.</summary>
    /// <exception cref="FormatException">The background is not a colour.</exception>
    public void SetPictureOptions(PictureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_state.Source is null || options == _state.Options) return;
        Change(WithOptions(_state, options));
    }

    /// <summary>Resizes the drawing and moves the connection points along. With proportions kept, the other side follows the changed one.</summary>
    /// <remarks>A picture never distorts: when only the box changes shape, the picture is fitted into it.</remarks>
    public void Resize(double width, double height, bool keepProportions)
    {
        var glyph = _state.Glyph;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        if (keepProportions)
        {
            double byWidth = width / glyph.Width, byHeight = height / glyph.Height;
            var scale = Math.Abs(byWidth - 1) >= Math.Abs(byHeight - 1) ? byWidth : byHeight;
            scale = Math.Clamp(scale, 1 / Math.Min(glyph.Width, glyph.Height), MaxSize / Math.Max(glyph.Width, glyph.Height));
            (width, height) = (glyph.Width * scale, glyph.Height * scale);
        }

        width = Math.Round(Math.Clamp(width, 1, MaxSize), 4);
        height = Math.Round(Math.Clamp(height, 1, MaxSize), 4);
        double sx = width / glyph.Width, sy = height / glyph.Height;
        if (sx == 1 && sy == 1) return;
        if (glyph is { Paths.Count: 0, Images: [var image] })
        {
            var filled = Math.Max(image.Width / glyph.Width, image.Height / glyph.Height);
            sx = sy = filled * Math.Min(width / image.Width, height / image.Height);
        }

        Change(Stretched(_state, width, height, sx, sy));
    }

    /// <summary>"#RRGGBB", or null for the Object Styles colour.</summary>
    /// <exception cref="FormatException">One of them is not a colour.</exception>
    public void SetColors(string? outline, string? fill)
    {
        foreach (var color in new[] { outline, fill })
            if (color is not null && !Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                throw new FormatException($"\"{color}\" must look like #1A2B3C.");
        Change(_state with { Glyph = _state.Glyph with { OutlineColor = outline, FillColor = fill } });
    }

    public void SetCanRotate(bool value) => Change(_state with { Glyph = _state.Glyph with { CanRotate = value } });

    // --- Connection points, by position in Glyph.Ports
    /// <summary>
    /// The place a click means: on the outline or a line, end or centre of the drawing within <paramref name="reach"/>,
    /// else the click itself, kept inside the symbol. The side is the nearest one; the window lets the user change it.
    /// </summary>
    public (double X, double Y, Side Side) Snap(double x, double y, double reach)
    {
        var glyph = _state.Glyph;
        var pieces = new List<GlyphOutline.Piece>();
        // Ends of lines, the centre, and where the centre lines cross the drawing, such as the middle of a side.
        var special = new List<(double X, double Y)> { (0, 0) };
        foreach (var path in glyph.Paths)
        {
            GlyphOutline.AddPath(pieces, path.Data, path.X, path.Y);
            special.AddRange(PathScale.Ends(path.Data).Select(e => (e.X + path.X, e.Y + path.Y)));
        }

        if (glyph.Outline is { } outline) GlyphOutline.AddPath(pieces, outline, 0, 0);
        else GlyphOutline.AddImages(pieces, glyph);
        foreach (var p in pieces)
        {
            if (p.X1 != p.X2 && p.X1 * p.X2 <= 0) special.Add((0, p.Y1 + (p.Y2 - p.Y1) * p.X1 / (p.X1 - p.X2)));
            if (p.Y1 != p.Y2 && p.Y1 * p.Y2 <= 0) special.Add((p.X1 + (p.X2 - p.X1) * p.Y1 / (p.Y1 - p.Y2), 0));
        }

        var found = Closest(special) ?? Closest(pieces.Select(p => PictureImport.Nearest((x, y), (p.X1, p.Y1), (p.X2, p.Y2)))) ?? (x, y);
        double halfWidth = glyph.Width / 2, halfHeight = glyph.Height / 2;
        var at = (X: Tidy(found.X, halfWidth), Y: Tidy(found.Y, halfHeight));
        // Measured from the edges of the drawing, which can leave space around it.
        if (pieces.Count == 0) pieces.Add(new GlyphOutline.Piece(-halfWidth, -halfHeight, halfWidth, halfHeight));
        double left = pieces.Min(p => Math.Min(p.X1, p.X2)), right = pieces.Max(p => Math.Max(p.X1, p.X2));
        double top = pieces.Min(p => Math.Min(p.Y1, p.Y2)), bottom = pieces.Max(p => Math.Max(p.Y1, p.Y2));
        var side = new[] { Side.Left, Side.Right, Side.Top, Side.Bottom }.MinBy(s => s switch
        {
            Side.Left => at.X - left,
            Side.Right => right - at.X,
            Side.Top => at.Y - top,
            _ => bottom - at.Y,
        });
        return (at.X, at.Y, side);

        (double X, double Y)? Closest(IEnumerable<(double X, double Y)> places)
        {
            (double X, double Y)? best = null;
            var nearest = reach;
            foreach (var place in places)
            {
                var distance = Math.Sqrt((place.X - x) * (place.X - x) + (place.Y - y) * (place.Y - y));
                if (distance <= nearest) (best, nearest) = (place, distance);
            }

            return best;
        }

        // Short numbers for the file, but exactly on the edge when it is that close.
        static double Tidy(double value, double half) =>
            half - Math.Abs(value) < 0.01 ? (value < 0 ? -half : half) : Math.Round(value, 2) + 0.0;
    }

    /// <summary>Adds a point with a free name such as "port 1" and returns its position in the list.</summary>
    public int AddPort(double x, double y, Side side)
    {
        var glyph = _state.Glyph;
        var port = Inside(new GlyphPort(x, y, side, Name: FreePortName(glyph.Ports)), glyph);
        Change(_state with { Glyph = glyph with { Ports = [.. glyph.Ports, port] } });
        return glyph.Ports.Count;
    }

    /// <summary>Moves a point. Its side follows to the nearest one, unless the user had chosen another.</summary>
    public void MovePort(int port, double x, double y)
    {
        var old = Base.Glyph.Ports[port];
        var side = old.Side == Snap(old.X, old.Y, 0).Side ? Snap(x, y, 0).Side : old.Side;
        Change(WithPort(port, old with { X = x, Y = y, Side = side }));
    }

    /// <summary>Changes name, side, flow or system. A new name follows into the links. Throws <see cref="FormatException"/> for a name in use.</summary>
    public void EditPort(int port, GlyphPort value)
    {
        var old = _state.Glyph.Ports[port];
        var name = value.Name?.Trim();
        if (string.IsNullOrEmpty(name)) throw new FormatException("A connection point needs a name.");
        if (_state.Glyph.Ports.Where((_, i) => i != port).Any(p => Same(p.Name, name)))
            throw new FormatException($"Another connection point is named \"{name}\".");

        var next = WithPort(port, value with { Name = name, System = string.IsNullOrWhiteSpace(value.System) ? null : value.System!.Trim() });
        Change(name == old.Name ? next : WithLinkChange(next, new PortChange(old.Name!, name)));
    }

    /// <summary>Removes the point and the links to it.</summary>
    public void RemovePort(int port)
    {
        var glyph = _state.Glyph;
        var name = glyph.Ports[port].Name!;
        Change(WithLinkChange(_state with { Glyph = glyph with { Ports = glyph.Ports.Where((_, i) => i != port).ToList() } }, new PortChange(name, null)));
    }

    // --- Family link
    public FamilyDetails? Family { get; private set; }
    /// <summary>True edits the link of <see cref="FamilyDetails.Type"/> alone; false the one for all types.</summary>
    public bool ThisTypeOnly { get; private set; }

    /// <summary>Picks the family to link, with its saved links to this symbol, or no family. Not a change to save.</summary>
    /// <remarks>
    /// Changes to the links of another family are kept and saved too. A type without a link of its own
    /// starts with the links for all types.
    /// </remarks>
    public void SetFamily(FamilyDetails? family, bool thisTypeOnly)
    {
        Family = family;
        ThisTypeOnly = thisTypeOnly && family?.Type is not null;
        RaiseChanged();
    }

    /// <summary>Port name per connector of the family, null where it has no link; in the order of the connectors.</summary>
    public IReadOnlyList<string?> LinkedPorts => Matched(Family, CurrentLinks()).Select(l => PortNamed(l?.Port)).ToList();

    /// <summary>Links a connector, or unlinks it with null. A port takes one line, so another connector on the port loses it.</summary>
    public void Link(int connector, string? port)
    {
        if (Family is null) throw new InvalidOperationException("No family is picked.");
        var name = PortNamed(port);
        if (port is not null && name is null) throw new ArgumentException($"There is no connection point \"{port}\".", nameof(port));
        if (Same(LinkedPorts[connector], name)) return;
        Change(WithLinkChange(_state, new UserLink(Family, Scope, connector, name, CurrentLinks())));
    }

    /// <summary>Links every connector without a link to the one free port whose system and flow fit it. Doubtful ones stay open.</summary>
    public void LinkByRule()
    {
        if (Family is null) return;
        var linked = LinkedPorts.ToArray();
        var links = CurrentLinks();
        var next = _state;
        while (true)
        {
            var choices = Enumerable.Range(0, linked.Length)
                .Select(c => linked[c] is null ? BestPorts(Family.Connectors[c], linked) : []).ToList();
            // A port that is the only choice of two connectors belongs to neither.
            var clear = Enumerable.Range(0, linked.Length)
                .Where(c => choices[c].Count == 1 && choices.Count(o => o.Count == 1 && o[0] == choices[c][0]) == 1).ToList();
            if (clear.Count == 0) break;
            foreach (var c in clear)
            {
                linked[c] = choices[c][0];
                next = WithLinkChange(next, new UserLink(Family, Scope, c, linked[c], links));
                links = Linked(Family, links, c, linked[c]);
            }
        }

        Change(next);
    }

    public void ClearLinks()
    {
        if (CurrentLinks() is { Count: > 0 } seen) Change(WithLinkChange(_state, new UserLink(Family!, Scope, null, null, seen)));
    }

    /// <summary>
    /// Forgets the unsaved changes to the links of the picked family, or of its type with
    /// <see cref="ThisTypeOnly"/>, for good: undo does not bring them back. Links still follow renamed points.
    /// </summary>
    public void DropLinkChanges()
    {
        if (Family is null || !_state.Links.Any(IsDropped)) return;
        _state = Without(_state);
        Forget(_undo);
        Forget(_redo);
        _naming = false;
        RaiseChanged();

        bool IsDropped(LinkChange change) => change is Assignment link
            && Same(link.Family.Name, Family.Name) && string.Equals(link.Type, Scope, StringComparison.OrdinalIgnoreCase);

        State Without(State state) => state with { Links = state.Links.Where(c => !IsDropped(c)).ToList() };

        // Steps that did nothing else are gone.
        void Forget(Stack<State> steps)
        {
            var kept = new List<State>();
            foreach (var step in steps.Select(Without))
                if (!step.IsLike(kept.Count == 0 ? _state : kept[kept.Count - 1])) kept.Add(step);
            steps.Clear();
            for (var i = kept.Count - 1; i >= 0; i--) steps.Push(kept[i]);
        }
    }

    /// <summary>
    /// Why this cannot be saved, in words for the user, or null. Looks at the disk once after every change;
    /// <see cref="Save"/> looks again.
    /// </summary>
    public string? Problem
    {
        get
        {
            if (!_problem.IsKnown) _problem = (FindProblem(), true);
            return _problem.Problem ?? (IsEmpty ? "Nothing is drawn yet. Draw a line or add a text." : null);
        }
    }

    private bool IsEmpty => _state.Drawing.Shapes.Count == 0 && _state.Glyph.Images.Count == 0;

    private string? FindProblem()
    {
        if (string.IsNullOrWhiteSpace(_folder) || !FolderIsValid) return $"The symbol folder \"{_folder}\" is not a valid path.";
        if (NameProblem(Name) is { } problem) return problem;
        if (!Same(Name, _opened) && File.Exists(PathOf(Name + ".json")))
            return $"There is already a symbol named \"{Name}\". Choose another name, or open that one to change it.";
        if (Same(Name, _opened) && ProblemWithOwnFile() is { } own) return own;
        if (_state.Source is not null && _state.Glyph.Outline is null)
            return "Nothing of the picture is left to see. Lower the tolerance or choose another background colour.";
        if (NewPictureFile() is { } picture && File.Exists(PathOf(picture)) && !MayOverwrite(picture))
            return $"The picture {picture} is already in the symbol folder and may belong to something else. Choose another name.";
        if (!HasLinksToSave) return null;
        try
        {
            ReadLinks(_folder);
            return null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>What saving does that the user may not expect, or null. It does not keep the symbol from being saved.</summary>
    public string? Notice
    {
        get
        {
            var notices = new List<string>();
            if (!Same(Name, _opened) && SymbolCatalog.BuiltIn.Contains(Name))
                notices.Add($"This will replace the built-in symbol {Name} in every drawing.");
            foreach (var (family, type) in _state.Links.OfType<Assignment>().Select(l => (l.Family.Name, l.Type)).Distinct())
                if (_links.Find(family, type) is { } link && !Same(link.Symbol, Name))
                    notices.Add($"This will give {family}{(type is null ? "" : $", type {type}")} this symbol in place of {link.Symbol}.");
            if (_fileText is not null && Same(Name, _opened) && HasComments(_fileText))
                notices.Add($"Saving loses the comments in {Name}.json.");
            if (_linksHaveComments && LinksAreWritten())
                notices.Add($"Saving loses the comments in {FamilyLinks.FileName}.");
            return notices.Count == 0 ? null : string.Join(" ", notices);
        }
    }

    private bool LinksAreWritten()
    {
        LinksAfterChanges(_links, out var isChanged);
        return isChanged;
    }

    private static bool HasComments(string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
            return false;
        }
        catch (JsonException)
        {
            return true; // It was read before, with comments allowed.
        }
    }

    /// <summary>
    /// Writes the picture, the symbol file and the family links; nothing is half written when one fails.
    /// The family is assigned to this symbol with <see cref="AssignFamily"/> or when the user changed its links.
    /// Undo starts again from here, because older states may need a picture that is now replaced.
    /// </summary>
    /// <param name="writePng">Writes the picture as a PNG to a full path.</param>
    /// <exception cref="FormatException">There is a <see cref="Problem"/>; nothing is written.</exception>
    public void Save(Action<PixelImage, string> writePng)
    {
        ArgumentNullException.ThrowIfNull(writePng);
        EndDrag(keep: true);
        _problem = default;
        if (Problem is { } problem) throw new FormatException(problem);
        Directory.CreateDirectory(_folder);

        var glyph = _state.Glyph;
        var links = _links;
        string text;
        var files = new FileSet(_folder);
        try
        {
            if (NewPictureFile() is { } picture)
            {
                if (Picture is { } pixels) files.Add(picture, path => writePng(pixels, path));
                else files.Add(picture, path => File.Copy(OwnImage()!, path));
                glyph = glyph with
                {
                    Images = glyph.Images.Select(i => _state.Source is not null || i.File == OwnImage() ? i with { File = PathOf(picture) } : i).ToList(),
                };
            }

            text = SymbolFile.Write(glyph);
            files.Add(Name + ".json", path => File.WriteAllText(path, text));
            if (HasLinksToSave)
            {
                links = LinksAfterChanges(ReadLinks(_folder), out var isChanged);
                if (isChanged) files.Add(FamilyLinks.FileName, path => File.WriteAllText(path, links.Write()));
            }

            files.Commit();
        }
        finally
        {
            files.CleanUp();
        }

        _links = links;
        _linksHaveComments = LinkFileHasComments();
        Start(_state with { Glyph = glyph, Links = [] }, opened: Name, isChange: false, text);
    }

    // ------------------------------------------------------------ changes

    /// <summary>Starts with the links others may have changed since the catalog was loaded.</summary>
    private void StartNew(State state, string? opened, bool isChange, string? fileText = null)
    {
        _links = LinksOnDisk();
        _linksHaveComments = LinkFileHasComments();
        Start(state, opened, isChange, fileText);
    }

    private void Start(State state, string? opened, bool isChange, string? fileText)
    {
        _fileText = fileText;
        _undo.Clear();
        _redo.Clear();
        _naming = false;
        _beforeDrag = null;
        _opened = opened;
        _ownPictures = opened is null ? [] : state.Glyph.Images.Where(i => i.File is not null).Select(i => Path.GetFileName(i.File!)).ToList();
        _state = state;
        _unchanged = isChange ? null : state;
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        _problem = default;
        Changed?.Invoke();
    }

    private void Change(State next, bool naming = false)
    {
        if (next == _state) return;
        if (_beforeDrag is not null)
        {
            // Nothing on disk matters to where a line is, so a moving mouse makes nobody look there.
            _state = next;
            Changed?.Invoke();
            return;
        }

        if (!naming || !_naming) _undo.Push(_state);
        _naming = naming;
        _redo.Clear();
        _state = next;
        RaiseChanged();
    }

    private void Step(Stack<State> from, Stack<State> to)
    {
        if (_beforeDrag is not null)
        {
            EndDrag(keep: false);
            return;
        }

        if (from.Count == 0) return;
        to.Push(_state);
        _state = from.Pop();
        _naming = false;
        RaiseChanged();
    }

    private State Blank(string name) => new(FreeName(name), new SymbolGlyph
    {
        Width = 90, Height = 60, OneLinePerPort = true,
        Paths = [new GlyphPath("M -45 -30 L 45 -30 L 45 30 L -45 30 Z", GlyphFill.Body)],
    });

    private static State WithPicture(State state, PixelImage picture, bool isJpeg)
    {
        var old = state.Glyph;
        var scale = Math.Max(old.Width, old.Height) / Math.Max(picture.Width, picture.Height);
        double width = Math.Max(1, Math.Round(picture.Width * scale, 4)), height = Math.Max(1, Math.Round(picture.Height * scale, 4));
        var empty = state with
        {
            Glyph = old with { Paths = [], Images = [], Outline = null },
            Drawing = state.Drawing.Remove(state.Drawing.Curves.Select(c => c.Id).ToList()),
        };
        var next = Stretched(empty, width, height, width / old.Width, height / old.Height);
        next = next with { Glyph = next.Glyph with { Images = [new GlyphImage("", width, height)] }, Source = picture };
        return WithOptions(next, PictureImport.Suggest(picture, isJpeg));
    }

    private static State WithOptions(State state, PictureOptions options)
    {
        var image = state.Glyph.Images[0] with { Recolor = options.Recolor };
        return state with
        {
            Options = options,
            Glyph = state.Glyph with
            {
                Images = [image],
                // The picture is off the centre when something is drawn beside it.
                Outline = PictureImport.Outline(PictureImport.Apply(state.Source!, options), image.Width, image.Height) is { } outline
                    ? image.X == 0 && image.Y == 0 ? outline : PathScale.Apply(outline, 1, 1, image.X, image.Y)
                    : null,
            },
        };
    }

    private PixelImage Applied(PixelImage source, PictureOptions options)
    {
        if (_applied is not { } last || !ReferenceEquals(last.Source, source) || last.Options != options)
            _applied = last = (source, options, PictureImport.Apply(source, options));
        return last.Applied;
    }

    /// <summary>The symbol in a box of another size, with everything in it scaled around the centre. Text keeps its size.</summary>
    private static State Stretched(State state, double width, double height, double sx, double sy)
    {
        var glyph = state.Glyph;
        var drawing = state.Drawing.Stretch(sx, sy);
        var scaled = glyph with
        {
            Width = width,
            Height = height,
            Paths = drawing.Paths(),
            Images = glyph.Images.Select(i => i with { X = i.X * sx, Y = i.Y * sy, Width = i.Width * sx, Height = i.Height * sy }).ToList(),
            Texts = TextsOf(drawing),
            Anchors = glyph.Anchors.ToDictionary(a => a.Key, a => (a.Value.X * sx, a.Value.Y * sy)),
            Outline = glyph.Outline is null ? null : PathScale.Apply(glyph.Outline, sx, sy),
        };
        scaled = scaled with { Ports = glyph.Ports.Select(p => Inside(p with { X = p.X * sx, Y = p.Y * sy }, scaled)).ToList() };
        return state with { Glyph = scaled, Drawing = drawing };
    }

    // ------------------------------------------------------------ connection points

    private State WithPort(int port, GlyphPort value)
    {
        var ports = _state.Glyph.Ports.ToList();
        ports[port] = Inside(value, _state.Glyph);
        return _state with { Glyph = _state.Glyph with { Ports = ports } };
    }

    private static GlyphPort Inside(GlyphPort port, SymbolGlyph glyph) => port with
    {
        X = Math.Clamp(port.X, -glyph.Width / 2, glyph.Width / 2),
        Y = Math.Clamp(port.Y, -glyph.Height / 2, glyph.Height / 2),
    };

    private static string FreePortName(IReadOnlyList<GlyphPort> ports)
    {
        for (var i = 1; ; i++)
            if (!ports.Any(p => Same(p.Name, $"port {i}"))) return $"port {i}";
    }

    /// <summary>Links go by name, so points without one get it here.</summary>
    private static SymbolGlyph WithNamedPorts(SymbolGlyph glyph)
    {
        var ports = glyph.Ports.ToList();
        for (var i = 0; i < ports.Count; i++)
            if (string.IsNullOrWhiteSpace(ports[i].Name)) ports[i] = ports[i] with { Name = FreePortName(ports) };
        return glyph with { Ports = ports };
    }

    private string? PortNamed(string? name) => name is null ? null : _state.Glyph.Ports.Select(p => p.Name).FirstOrDefault(p => Same(p, name));

    // ------------------------------------------------------------ links

    /// <summary>The type whose link is edited, or null for all types.</summary>
    private string? Scope => ThisTypeOnly ? Family?.Type : null;

    /// <summary>The links of the picked family to this symbol as they are now.</summary>
    private IReadOnlyList<ConnectorLink> CurrentLinks() =>
        Family is null ? [] : LinksOf(Replay(_links, out _), Family.Name, Scope) ?? [];

    /// <summary>Marks a link to the symbol being edited, whatever its name.</summary>
    private const string ThisSymbol = "";

    /// <summary>The links of a family type, else those for all types, or null when they are not to this symbol.</summary>
    private static IReadOnlyList<ConnectorLink>? LinksOf(FamilyLinks links, string family, string? type)
    {
        var link = links.Families.FirstOrDefault(l => l.IsFor(family, type)) ?? links.Families.FirstOrDefault(l => l.IsFor(family, null));
        return link?.Symbol == ThisSymbol ? link.Connectors : null;
    }

    /// <summary>Does every change to the links on these ones. Links to the edited symbol have the name <see cref="ThisSymbol"/>.</summary>
    /// <param name="byUser">Family and type of the links the user changed, not counting those that only followed a point.</param>
    private FamilyLinks Replay(FamilyLinks start, out List<(string Family, string? Type)> byUser)
    {
        byUser = [];
        var links = new FamilyLinks(start.Families.Select(l => Same(l.Symbol, _opened) ? l with { Symbol = ThisSymbol } : l).ToList());
        foreach (var change in _state.Links)
        {
            if (change is PortChange port)
            {
                links = new FamilyLinks(links.Families.Select(l => l.Symbol == ThisSymbol ? Following(l, port) : l).ToList());
            }
            else if (change is Assignment user)
            {
                // Without links to this symbol, because someone gave the family another one: what the user saw.
                var old = LinksOf(links, user.Family.Name, user.Type) ?? user.Seen;
                var connectors = change is not UserLink link ? old
                    : link.Connector is { } connector ? Linked(user.Family, old, connector, link.Port)
                    : old.Where(l => !user.Seen.Any(s => Same(s.Port, l.Port) && IsSameConnector(s, l))).ToList();
                links = links.With(new FamilyLink(user.Family.Name, ThisSymbol, user.Type) { Connectors = connectors });
                if (!byUser.Any(b => links.Families[links.Families.Count - 1].IsFor(b.Family, b.Type)))
                    byUser.Add((user.Family.Name, user.Type));
            }
        }

        return links;
    }

    private static FamilyLink Following(FamilyLink link, PortChange change)
    {
        if (!link.Connectors.Any(c => Same(c.Port, change.Port))) return link;
        return link with
        {
            Connectors = change.NewName is { } name
                ? link.Connectors.Select(c => Same(c.Port, change.Port) ? c with { Port = name } : c).ToList()
                : link.Connectors.Where(c => !Same(c.Port, change.Port)).ToList(),
        };
    }

    private static bool IsSameConnector(ConnectorLink a, ConnectorLink b) =>
        a.Id != FamilyConnector.UnknownId && b.Id != FamilyConnector.UnknownId
            ? a.Id == b.Id
            : (a.Origin, a.Direction) == (b.Origin, b.Direction);

    /// <summary>What to write, given the links on disk.</summary>
    private FamilyLinks LinksAfterChanges(FamilyLinks onDisk, out bool isChanged)
    {
        var links = Replay(onDisk, out var byUser);
        FamilyLinks result;
        if (Same(Name, _opened))
        {
            result = new FamilyLinks(links.Families.Select(l => l.Symbol == ThisSymbol ? l with { Symbol = Name } : l).ToList());
            isChanged = byUser.Count > 0 || !result.Families.Select(l => l.Connectors).SequenceEqual(onDisk.Families.Select(l => l.Connectors));
            return result;
        }

        // Under a new name, links that only followed a point stay with the symbol they belong to.
        result = onDisk;
        foreach (var (family, type) in byUser)
            result = result.With(links.Families.First(l => l.IsFor(family, type)) with { Symbol = Name });
        isChanged = byUser.Count > 0;
        return result;
    }

    /// <summary>The link of each connector, found as the drawing finds it, each link for one connector.</summary>
    private static ConnectorLink?[] Matched(FamilyDetails? family, IReadOnlyList<ConnectorLink> links)
    {
        if (family is null) return [];
        var all = new FamilyLink(family.Name, "") { Connectors = links };
        var result = new ConnectorLink?[family.Connectors.Count];
        // By id and place first, so that a mere match by system never takes the link of another connector.
        foreach (var bySystem in new[] { false, true })
        {
            for (var i = 0; i < result.Length; i++)
            {
                var c = family.Connectors[i];
                if (result[i] is not null) continue;
                var end = new EdgeEndpoint { ConnectorId = c.Id, LocalOrigin = c.Origin, LocalNormal = c.Direction };
                if (all.Match(end, bySystem ? c.System : null) is { } link && !result.Any(r => ReferenceEquals(r, link)))
                    result[i] = link;
            }
        }

        return result;
    }

    /// <summary>The links with one connector on another port, or on none.</summary>
    private static IReadOnlyList<ConnectorLink> Linked(
        FamilyDetails family, IReadOnlyList<ConnectorLink> links, int connector, string? port)
    {
        var c = family.Connectors[connector];
        var old = Matched(family, links)[connector];
        var result = links.Where(l => !ReferenceEquals(l, old) && !Same(l.Port, port)
            && (c.Id == FamilyConnector.UnknownId || l.Id != c.Id)).ToList();
        if (port is null) return result;
        // A known id is worth keeping when this time only the family itself could be read.
        result.Add(old is not null && c.Id == FamilyConnector.UnknownId
            ? old with { Port = port }
            : new ConnectorLink(c.Id, port, c.Description, c.System, c.Origin, c.Direction));
        return result;
    }

    private static State WithLinkChange(State state, LinkChange change) => state with { Links = [.. state.Links, change] };

    /// <summary>
    /// The free ports that suit a connector best: with its system and flow named, else with one of them
    /// named, else with neither.
    /// </summary>
    private List<string> BestPorts(FamilyConnector connector, string?[] linked)
    {
        var fitting = _state.Glyph.Ports
            .Where(p => !linked.Any(l => Same(l, p.Name))
                && (p.System is null || Same(p.System, connector.System))
                && (p.Flow == PortFlow.Any || connector.Flow == PortFlow.Any || p.Flow == connector.Flow))
            .Select(p => (Name: p.Name!, Score: (p.System is null ? 0 : 2) + (p.Flow != PortFlow.Any && p.Flow == connector.Flow ? 1 : 0)))
            .ToList();
        return fitting.Where(p => p.Score == fitting.Max(f => f.Score)).Select(p => p.Name).ToList();
    }

    /// <summary>A renamed point can have links nobody here has seen yet, but only when the symbol was there before.</summary>
    private bool HasLinksToSave => _state.Links.Any(c => c is Assignment || Same(Name, _opened));

    /// <summary>A file with a mistake must not keep a symbol from opening; <see cref="Problem"/> reports it when it matters.</summary>
    private FamilyLinks LinksOnDisk()
    {
        try
        {
            return FamilyLinks.Load(_folder);
        }
        catch (Exception)
        {
            return _catalog.Links;
        }
    }

    private bool LinkFileHasComments()
    {
        try
        {
            return FamilyLinks.ReadFile(_folder) is { } json && HasComments(json);
        }
        catch (Exception)
        {
            return false; // Saving reports a file that cannot be read.
        }
    }

    /// <summary>The links as they are on disk now, so that what others changed is kept.</summary>
    private static FamilyLinks ReadLinks(string folder)
    {
        try
        {
            return FamilyLinks.Load(folder);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new FormatException($"{FamilyLinks.FileName} has a mistake, so it cannot be changed: {ex.Message}", ex);
        }
    }

    // ------------------------------------------------------------ names and files

    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>On .NET Framework, Path.Combine throws for a character that no path can have.</summary>
    private bool FolderIsValid => _folder.IndexOfAny(Path.GetInvalidPathChars()) < 0;

    private string PathOf(string file) => Path.Combine(_folder, file);

    /// <summary>The rules of Windows, wherever this runs, because folders are shared.</summary>
    private static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The symbol needs a name.";
        if (name.Any(IsInvalid)) return "The name may not contain any of < > : \" / \\ | ? *";
        if (name[0] == ' ' || name[name.Length - 1] is ' ' or '.') return "The name may not start with a space, or end with a space or a dot.";
        if (Same(name, nameof(SymbolKind.Plain))) return "The name Plain is reserved for components without a symbol.";
        // Windows reserves these with any extension too.
        return Regex.IsMatch(name.Split('.')[0].TrimEnd(), "^(CON|PRN|AUX|NUL|CONIN\\$|CONOUT\\$|(COM|LPT)[0-9\u00B9\u00B2\u00B3])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? $"Windows does not allow the name \"{name}\"." : null;
    }

    private static bool IsInvalid(char c) => c < ' ' || "<>:\"/\\|?*".IndexOf(c) >= 0;

    /// <summary>The name itself, or with a number, so that it replaces no file and no built-in symbol.</summary>
    private string FreeName(string name)
    {
        var clean = new string(name.Select(c => IsInvalid(c) ? '-' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "Symbol";
        if (NameProblem(clean) is not null) clean += " symbol";
        if (NameProblem(clean) is not null) clean = "Symbol"; // Such as "CON.x symbol".
        for (var i = 1; ; i++)
        {
            var free = i == 1 ? clean : $"{clean} {i}";
            if (_catalog.Contains(free) || Enum.GetNames<SymbolKind>().Any(n => Same(n, free))) continue;
            if (FolderIsValid && new[] { ".json", ".png" }.Any(e => File.Exists(PathOf(free + e)))) continue;
            return free;
        }
    }

    /// <summary>The picture on disk that is named after the opened symbol, when it uses one.</summary>
    private string? OwnImage() => _state.Glyph.Images.Select(i => i.File)
        .FirstOrDefault(f => !string.IsNullOrEmpty(f) && Same(Path.GetFileNameWithoutExtension(f), _opened));

    /// <summary>
    /// File name of the picture that saving writes, or null when there is none: the imported one, or a
    /// copy of the symbol's own so that a symbol saved under a new name does not depend on the old one.
    /// </summary>
    private string? NewPictureFile() =>
        _state.Source is not null ? Name + ".png"
        : !Same(Name, _opened) && OwnImage() is { } own ? Name + Path.GetExtension(own)
        : null;

    private bool MayOverwrite(string picture) =>
        Same(Name, _opened) && _ownPictures.Any(p => Same(p, picture)) && !IsUsedByAnother(picture);

    /// <summary>Looks at the text of the other symbol files, because one with a mistake can use the picture too.</summary>
    private bool IsUsedByAnother(string picture)
    {
        var name = new Regex("[\"/\\\\]" + Regex.Escape(picture) + "\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        try
        {
            return Directory.GetFiles(_folder, "*.json").Where(f => !Same(Path.GetFileNameWithoutExtension(f), _opened))
                .Any(f => name.IsMatch(Unescaped(File.ReadAllText(f))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // One that cannot be read may use it.
        }

        static string Unescaped(string json) => Regex.Replace(
            json, "\\\\u([0-9a-fA-F]{4})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
    }

    private string? ProblemWithOwnFile()
    {
        try
        {
            var file = PathOf(_opened + ".json");
            return !File.Exists(file) || File.ReadAllText(file) == _fileText ? null
                : $"\"{Name}\" was changed outside this window while it was open here. Choose another name to keep both.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The file of \"{Name}\" cannot be read now, so it is not replaced. {ex.Message}";
        }
    }
}
