using System.Text.Json;
using System.Text.RegularExpressions;
using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// Everything the symbol window edits, without the window: the symbol, its connection points and the
/// links of one family. Every change can be undone. The window shows this and calls it, and decides nothing.
/// </summary>
public sealed class SymbolSession
{
    private const double MaxSide = 90, MaxSize = 2000;

    /// <summary>What undo goes back to. The applied picture is not kept: it can be 64 MB and is quick to make again.</summary>
    private sealed record State(string Name, SymbolGlyph Glyph)
    {
        /// <summary>The picture as imported. It is then the first image of the glyph.</summary>
        public PixelImage? Source { get; init; }
        public PictureOptions? Options { get; init; }

        /// <summary>Family links that differ from the saved ones.</summary>
        public IReadOnlyList<LinkEdit> Links { get; init; } = [];
    }

    /// <param name="ByUser">False when a link only follows a connection point that was renamed or removed.</param>
    private sealed record LinkEdit(FamilyLink Link, bool ByUser);

    private readonly string _folder;
    private readonly SymbolCatalog _catalog;
    private readonly Stack<State> _undo = new();
    private readonly Stack<State> _redo = new();

    private State _state;
    private State? _unchanged;
    private bool _naming;

    /// <summary>File name, without extension, of the symbol that was opened or last saved; null for a new one.</summary>
    private string? _opened;
    private FamilyLinks _links;

    /// <summary>Picture files of the saved symbol, which it may overwrite.</summary>
    private IReadOnlyList<string> _ownPictures = [];
    private (PixelImage Source, PictureOptions Options, PixelImage Applied)? _applied;

    public SymbolSession(string folder, SymbolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(catalog);
        _folder = folder;
        _catalog = catalog;
        _links = catalog.Links;
        _state = _unchanged = Blank();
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
            var file = _state == _unchanged && _opened is not null ? PathOf(_opened + ".png") : _state.Name + ".png";
            return _state.Glyph with { Images = [_state.Glyph.Images[0] with { File = file }] };
        }
    }

    /// <summary>The imported picture with its options applied, for the preview; null for line art or a picture already on disk.</summary>
    public PixelImage? Picture => _state.Source is null ? null : Applied(_state.Source, _state.Options!);
    /// <summary>The picture as it was imported, or null when there is no <see cref="Picture"/>.</summary>
    public PixelImage? OriginalPicture => _state.Source;
    public PictureOptions? PictureOptions => _state.Options;

    public bool IsDirty => !ReferenceEquals(_state, _unchanged);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    // --- Starting points. Each one replaces the symbol, clears undo and is not itself a change to save, except a copy or a picture.
    /// <summary>Opens one of the user's symbols, or a built-in one as a copy under a free name.</summary>
    /// <exception cref="FormatException">The symbol does not exist, has no drawing to start from, or its file has a mistake.</exception>
    /// <exception cref="JsonException">Its file is not valid JSON.</exception>
    public void Open(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (NameProblem(name) is null && File.Exists(PathOf(name + ".json")))
        {
            // From the file, which may be newer than the catalog.
            var glyph = SymbolFile.Parse(File.ReadAllText(PathOf(name + ".json")), _folder);
            Start(new State(name, WithNamedPorts(glyph)), opened: name, isChange: false);
            return;
        }

        var builtIn = _catalog.Get(name) ?? throw new FormatException($"There is no drawing named \"{name}\" to start from.");
        Start(new State(FreeName(name), WithNamedPorts(builtIn with { OneLinePerPort = true })), opened: null, isChange: true);
    }

    /// <summary>A plain frame of 90 by 60 under a free name.</summary>
    public void NewBlank() => Start(Blank(), opened: null, isChange: false);

    /// <summary>A new symbol from a picture. The longest side becomes 90; suggested options are applied.</summary>
    public void NewFromPicture(string name, PixelImage picture, bool isJpeg)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(picture);
        // Pictures stay upright; the user can let the symbol turn.
        var empty = new SymbolGlyph { Width = MaxSide, Height = MaxSide, Paths = [], OneLinePerPort = true, CanRotate = false };
        Start(WithPicture(new State(FreeName(name), empty), picture, isJpeg), opened: null, isChange: true);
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

        Change(_state with { Glyph = Scaled(glyph, width, height, sx, sy) });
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
        var old = _state.Glyph.Ports[port];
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
        Change(name == old.Name ? next : WithLinkedPort(next, old.Name!, name));
    }

    /// <summary>Removes the point and the links to it.</summary>
    public void RemovePort(int port)
    {
        var glyph = _state.Glyph;
        var name = glyph.Ports[port].Name!;
        Change(WithLinkedPort(_state with { Glyph = glyph with { Ports = glyph.Ports.Where((_, i) => i != port).ToList() } }, name, null));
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
        Changed?.Invoke();
    }

    /// <summary>Port name per connector of the family, null where it has no link; in the order of the connectors.</summary>
    public IReadOnlyList<string?> LinkedPorts => Matched().Select(l => PortNamed(l?.Port)).ToList();

    /// <summary>Links a connector, or unlinks it with null. A port takes one line, so another connector on the port loses it.</summary>
    public void Link(int connector, string? port)
    {
        if (Family is null) throw new InvalidOperationException("No family is picked.");
        var name = PortNamed(port);
        if (port is not null && name is null) throw new ArgumentException($"There is no connection point \"{port}\".", nameof(port));
        if (Same(LinkedPorts[connector], name)) return;
        Change(WithLinks(Linked(CurrentLinks(), connector, name)));
    }

    /// <summary>Links every connector without a link to the one free port whose system and flow fit it. Doubtful ones stay open.</summary>
    public void LinkByRule()
    {
        if (Family is null) return;
        var linked = LinkedPorts.ToArray();
        var links = CurrentLinks();
        var any = false;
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
                links = Linked(links, c, linked[c]);
            }

            any = true;
        }

        if (any) Change(WithLinks(links));
    }

    public void ClearLinks()
    {
        if (CurrentLinks().Count > 0) Change(WithLinks([]));
    }

    /// <summary>Forgets the unsaved link edits of the current family.</summary>
    public void DropLinkChanges() => throw new NotImplementedException();

    /// <summary>Why this cannot be saved, in words for the user, or null.</summary>
    public string? Problem
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_folder) || !FolderIsValid) return $"The symbol folder \"{_folder}\" is not a valid path.";
            if (NameProblem(Name) is { } problem) return problem;
            if (!Same(Name, _opened) && File.Exists(PathOf(Name + ".json")))
                return $"There is already a symbol named \"{Name}\". Choose another name, or open that one to change it.";
            if (_state.Source is not null && _state.Glyph.Outline is null)
                return "Nothing of the picture is left to see. Lower the tolerance or choose another background colour.";
            if (NewPictureFile() is { } picture && File.Exists(PathOf(picture)) && !MayOverwrite(picture))
                return $"The picture {picture} is already in the symbol folder and may belong to something else. Choose another name.";
            if (LinksToSave().Count == 0) return null;
            try
            {
                ReadLinks();
                return null;
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                return ex.Message;
            }
        }
    }

    /// <summary>
    /// Writes the picture, the symbol file and the family links; nothing is half written when one fails.
    /// The family is assigned to this symbol whenever one is picked and the user changed its links.
    /// Undo starts again from here, because older states may need a picture that is now replaced.
    /// </summary>
    /// <param name="writePng">Writes the picture as a PNG to a full path.</param>
    /// <exception cref="FormatException">There is a <see cref="Problem"/>; nothing is written.</exception>
    public void Save(Action<PixelImage, string> writePng)
    {
        ArgumentNullException.ThrowIfNull(writePng);
        if (Problem is { } problem) throw new FormatException(problem);
        Directory.CreateDirectory(_folder);

        var glyph = _state.Glyph;
        var links = _links;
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

            files.Add(Name + ".json", path => File.WriteAllText(path, SymbolFile.Write(glyph)));
            if (LinksToSave() is { Count: > 0 } edits)
            {
                links = ReadLinks();
                foreach (var edit in edits)
                {
                    // Someone else may have given the family another symbol since; then only the user's own change counts.
                    if (edit.ByUser || links.Families.Any(l => l.IsFor(edit.Link.Family, edit.Link.Type) && Same(l.Symbol, _opened)))
                        links = links.With(edit.Link with { Symbol = Name });
                }

                files.Add(FamilyLinks.FileName, path => File.WriteAllText(path, links.Write()));
            }

            files.Commit();
        }
        finally
        {
            files.CleanUp();
        }

        _links = links;
        Start(_state with { Glyph = glyph, Links = [] }, opened: Name, isChange: false);
    }

    // ------------------------------------------------------------ changes

    private void Start(State state, string? opened, bool isChange)
    {
        _undo.Clear();
        _redo.Clear();
        _naming = false;
        _opened = opened;
        _ownPictures = opened is null ? [] : state.Glyph.Images.Where(i => i.File is not null).Select(i => Path.GetFileName(i.File!)).ToList();
        _state = state;
        _unchanged = isChange ? null : state;
        Changed?.Invoke();
    }

    private void Change(State next, bool naming = false)
    {
        if (next == _state) return;
        if (!naming || !_naming) _undo.Push(_state);
        _naming = naming;
        _redo.Clear();
        _state = next;
        Changed?.Invoke();
    }

    private void Step(Stack<State> from, Stack<State> to)
    {
        if (from.Count == 0) return;
        to.Push(_state);
        _state = from.Pop();
        _naming = false;
        Changed?.Invoke();
    }

    private State Blank() => new(FreeName("Symbol"), new SymbolGlyph
    {
        Width = 90, Height = 60, OneLinePerPort = true,
        Paths = [new GlyphPath("M -45 -30 L 45 -30 L 45 30 L -45 30 Z", GlyphFill.Body)],
    });

    private static State WithPicture(State state, PixelImage picture, bool isJpeg)
    {
        var old = state.Glyph;
        var scale = Math.Max(old.Width, old.Height) / Math.Max(picture.Width, picture.Height);
        double width = Math.Max(1, Math.Round(picture.Width * scale, 4)), height = Math.Max(1, Math.Round(picture.Height * scale, 4));
        var glyph = Scaled(old with { Paths = [], Images = [], Outline = null }, width, height, width / old.Width, height / old.Height);
        glyph = glyph with { Images = [new GlyphImage("", width, height)] };
        return WithOptions(state with { Glyph = glyph, Source = picture }, PictureImport.Suggest(picture, isJpeg));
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
                Outline = PictureImport.Outline(PictureImport.Apply(state.Source!, options), image.Width, image.Height),
            },
        };
    }

    private PixelImage Applied(PixelImage source, PictureOptions options)
    {
        if (_applied is not { } last || !ReferenceEquals(last.Source, source) || last.Options != options)
            _applied = last = (source, options, PictureImport.Apply(source, options));
        return last.Applied;
    }

    /// <summary>The glyph in a box of another size, with everything in it scaled around the centre. Text keeps its size.</summary>
    private static SymbolGlyph Scaled(SymbolGlyph glyph, double width, double height, double sx, double sy)
    {
        var scaled = glyph with
        {
            Width = width,
            Height = height,
            Paths = glyph.Paths.Select(p => new GlyphPath(PathScale.Apply(p.Data, sx, sy, p.X * sx, p.Y * sy), p.Fill)).ToList(),
            Images = glyph.Images.Select(i => i with { X = i.X * sx, Y = i.Y * sy, Width = i.Width * sx, Height = i.Height * sy }).ToList(),
            Texts = glyph.Texts.Select(t => t with { X = t.X * sx, Y = t.Y * sy }).ToList(),
            Anchors = glyph.Anchors.ToDictionary(a => a.Key, a => (a.Value.X * sx, a.Value.Y * sy)),
            Outline = glyph.Outline is null ? null : PathScale.Apply(glyph.Outline, sx, sy),
        };
        return scaled with { Ports = glyph.Ports.Select(p => Inside(p with { X = p.X * sx, Y = p.Y * sy }, scaled)).ToList() };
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

    /// <summary>The link for a family type or, with null, for all types, when it is to this symbol.</summary>
    private FamilyLink? LinkOf(string family, string? type)
    {
        var edited = _state.Links.FirstOrDefault(e => e.Link.IsFor(family, type));
        if (edited is not null) return edited.Link;
        return _links.Families.FirstOrDefault(l => l.IsFor(family, type));
    }

    private IReadOnlyList<ConnectorLink> CurrentLinks()
    {
        if (Family is null) return [];
        var link = (ThisTypeOnly ? LinkOf(Family.Name, Family.Type) : null) ?? LinkOf(Family.Name, null);
        var isEdit = _state.Links.Any(e => ReferenceEquals(e.Link, link));
        return link is not null && (isEdit || Same(link.Symbol, _opened)) ? link.Connectors : [];
    }

    private ConnectorLink?[] Matched() => Matched(CurrentLinks());

    /// <summary>The link of each connector, found as the drawing finds it, each link for one connector.</summary>
    private ConnectorLink?[] Matched(IReadOnlyList<ConnectorLink> links)
    {
        if (Family is null) return [];
        var all = new FamilyLink(Family.Name, "") { Connectors = links };
        var result = new ConnectorLink?[Family.Connectors.Count];
        // By id and place first, so that a mere match by system never takes the link of another connector.
        foreach (var bySystem in new[] { false, true })
        {
            for (var i = 0; i < result.Length; i++)
            {
                var c = Family.Connectors[i];
                if (result[i] is not null) continue;
                var end = new EdgeEndpoint { ConnectorId = c.Id, LocalOrigin = c.Origin, LocalNormal = c.Direction };
                if (all.Match(end, bySystem ? c.System : null) is { } link && !result.Any(r => ReferenceEquals(r, link)))
                    result[i] = link;
            }
        }

        return result;
    }

    /// <summary>The links with one connector on another port, or on none.</summary>
    private IReadOnlyList<ConnectorLink> Linked(IReadOnlyList<ConnectorLink> links, int connector, string? port)
    {
        var c = Family!.Connectors[connector];
        var old = Matched(links)[connector];
        var result = links.Where(l => !ReferenceEquals(l, old) && !Same(l.Port, port)
            && (c.Id == FamilyConnector.UnknownId || l.Id != c.Id)).ToList();
        if (port is null) return result;
        // A known id is worth keeping when this time only the family itself could be read.
        result.Add(old is not null && c.Id == FamilyConnector.UnknownId
            ? old with { Port = port }
            : new ConnectorLink(c.Id, port, c.Description, c.System, c.Origin, c.Direction));
        return result;
    }

    private State WithLinks(IReadOnlyList<ConnectorLink> links) => WithEdit(_state,
        new LinkEdit(new FamilyLink(Family!.Name, Name, ThisTypeOnly ? Family.Type : null) { Connectors = links }, ByUser: true));

    private static State WithEdit(State state, LinkEdit edit) => state with
    {
        Links = [.. state.Links.Where(e => !e.Link.IsFor(edit.Link.Family, edit.Link.Type)), edit],
    };

    /// <summary>Renames or, with null, removes a port in the links of every family that uses this symbol.</summary>
    private State WithLinkedPort(State state, string port, string? name)
    {
        var all = state.Links.Concat(_links.Families
            .Where(l => Same(l.Symbol, _opened) && !state.Links.Any(e => e.Link.IsFor(l.Family, l.Type)))
            .Select(l => new LinkEdit(l, ByUser: false))).ToList();
        foreach (var edit in all.Where(e => e.Link.Connectors.Any(c => Same(c.Port, port))))
        {
            var connectors = name is null
                ? edit.Link.Connectors.Where(c => !Same(c.Port, port))
                : edit.Link.Connectors.Select(c => Same(c.Port, port) ? c with { Port = name } : c);
            state = WithEdit(state, edit with { Link = edit.Link with { Connectors = connectors.ToList() } });
        }

        return state;
    }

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

    /// <summary>Under a new name, links that only followed a port stay with the symbol they belong to.</summary>
    private IReadOnlyList<LinkEdit> LinksToSave() => _state.Links.Where(e => e.ByUser || Same(Name, _opened)).ToList();

    /// <summary>The links as they are on disk now, so that what others changed is kept.</summary>
    private FamilyLinks ReadLinks()
    {
        try
        {
            return FamilyLinks.Load(_folder);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new FormatException($"{FamilyLinks.FileName} has a mistake, so links cannot be added to it: {ex.Message}", ex);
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
        Same(Name, _opened) && _ownPictures.Any(p => Same(p, picture))
        && !_catalog.CustomNames.Where(n => !Same(n, _opened)).SelectMany(n => _catalog.Get(n)!.Images)
            .Any(i => i.File is not null && Same(Path.GetFileName(i.File), picture));

    /// <summary>Writes several files beside their final place, then puts all of them there or none.</summary>
    private sealed class FileSet(string folder)
    {
        private readonly List<(string Temporary, string Target, string Backup)> _files = [];
        private bool _keepBackups;

        public void Add(string name, Action<string> write)
        {
            var unique = Path.Combine(folder, "~" + Guid.NewGuid().ToString("N"));
            // Keeps the extension of a picture for the one who writes it; other names must not look like a symbol.
            var extension = Path.GetExtension(name);
            var temporary = unique + (Same(extension, ".json") ? ".tmp" : extension);
            _files.Add((temporary, Path.Combine(folder, name), unique + ".bak"));
            write(temporary);
        }

        public void Commit()
        {
            var done = 0;
            try
            {
                foreach (var (temporary, target, backup) in _files)
                {
                    if (File.Exists(target)) File.Replace(temporary, target, backup, ignoreMetadataErrors: true);
                    else File.Move(temporary, target);
                    done++;
                }
            }
            catch
            {
                for (var i = done; i >= 0; i--) PutBack(_files[i], wasDone: i < done);
                throw;
            }
        }

        private void PutBack((string Temporary, string Target, string Backup) file, bool wasDone)
        {
            try
            {
                // Also for the one that failed: Windows can have moved the old file away by then.
                if (File.Exists(file.Backup))
                {
                    if (File.Exists(file.Target)) File.Delete(file.Target);
                    File.Move(file.Backup, file.Target);
                }
                else if (wasDone)
                {
                    File.Delete(file.Target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _keepBackups = true; // The others are still put back, and what went wrong first is what the user gets to see.
            }
        }

        public void CleanUp()
        {
            foreach (var (temporary, _, backup) in _files)
            {
                TryDelete(temporary);
                if (!_keepBackups) TryDelete(backup);
            }
        }

        private static void TryDelete(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover is harmless; the symbol itself is saved.
            }
        }
    }
}
