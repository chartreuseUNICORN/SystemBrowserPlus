namespace SbPlus.Core.Symbols.Editing;

/// <summary>
/// Everything the symbol window edits, without the window: the symbol, its connection points and the
/// links of one family. Every change can be undone. The window shows this and calls it, and decides nothing.
/// </summary>
public sealed class SymbolSession
{
    public SymbolSession(string folder, SymbolCatalog catalog) => throw new NotImplementedException();

    /// <summary>Raised after every change, undo included.</summary>
    public event Action? Changed;

    /// <summary>Name the symbol is saved under, without extension.</summary>
    public string Name { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }

    /// <summary>The symbol as it would be saved now; pictures point at a file on disk only once saved.</summary>
    public SymbolGlyph Glyph => throw new NotImplementedException();

    /// <summary>The imported picture with its options applied, for the preview; null for line art or a picture already on disk.</summary>
    public PixelImage? Picture => throw new NotImplementedException();
    public PictureOptions? PictureOptions => throw new NotImplementedException();

    public bool IsDirty => throw new NotImplementedException();
    public bool CanUndo => throw new NotImplementedException();
    public bool CanRedo => throw new NotImplementedException();
    public void Undo() => throw new NotImplementedException();
    public void Redo() => throw new NotImplementedException();

    // --- Starting points. Each one replaces the symbol, clears undo and is not itself a change to save, except a copy or a picture.
    /// <summary>Opens one of the user's symbols, or a built-in one as a copy under a free name.</summary>
    public void Open(string name) => throw new NotImplementedException();
    /// <summary>A plain frame of 90 by 60 under a free name.</summary>
    public void NewBlank() => throw new NotImplementedException();
    /// <summary>A new symbol from a picture. The longest side becomes 90; suggested options are applied.</summary>
    public void NewFromPicture(string name, PixelImage picture, bool isJpeg) => throw new NotImplementedException();

    // --- Symbol
    /// <summary>Puts a picture in place of the drawing, keeping connection points at the same relative place.</summary>
    public void ReplacePicture(PixelImage picture, bool isJpeg) => throw new NotImplementedException();
    public void SetPictureOptions(PictureOptions options) => throw new NotImplementedException();
    /// <summary>Resizes the drawing and moves the connection points along. With proportions kept, the other side follows the changed one.</summary>
    public void Resize(double width, double height, bool keepProportions) => throw new NotImplementedException();
    /// <summary>"#RRGGBB", or null for the Object Styles colour.</summary>
    public void SetColors(string? outline, string? fill) => throw new NotImplementedException();
    public void SetCanRotate(bool value) => throw new NotImplementedException();

    // --- Connection points, by position in Glyph.Ports
    /// <summary>
    /// The place a click means: on the outline or a line, end or centre of the drawing within <paramref name="reach"/>,
    /// else the click itself, kept inside the symbol. The side is the nearest one; the window lets the user change it.
    /// </summary>
    public (double X, double Y, Side Side) Snap(double x, double y, double reach) => throw new NotImplementedException();
    /// <summary>Adds a point with a free name such as "port 1" and returns its position in the list.</summary>
    public int AddPort(double x, double y, Side side) => throw new NotImplementedException();
    public void MovePort(int port, double x, double y) => throw new NotImplementedException();
    /// <summary>Changes name, side, flow or system. A new name follows into the links. Throws <see cref="FormatException"/> for a name in use.</summary>
    public void EditPort(int port, GlyphPort value) => throw new NotImplementedException();
    /// <summary>Removes the point and the links to it.</summary>
    public void RemovePort(int port) => throw new NotImplementedException();

    // --- Family link
    public FamilyDetails? Family => throw new NotImplementedException();
    /// <summary>True edits the link of <see cref="FamilyDetails.Type"/> alone; false the one for all types.</summary>
    public bool ThisTypeOnly => throw new NotImplementedException();
    /// <summary>Picks the family to link, with its saved links to this symbol, or no family. Not a change to save.</summary>
    public void SetFamily(FamilyDetails? family, bool thisTypeOnly) => throw new NotImplementedException();
    /// <summary>Port name per connector of the family, null where it has no link; in the order of the connectors.</summary>
    public IReadOnlyList<string?> LinkedPorts => throw new NotImplementedException();
    /// <summary>Links a connector, or unlinks it with null. A port takes one line, so another connector on the port loses it.</summary>
    public void Link(int connector, string? port) => throw new NotImplementedException();
    /// <summary>Links every connector without a link to the one free port whose system and flow fit it. Doubtful ones stay open.</summary>
    public void LinkByRule() => throw new NotImplementedException();
    public void ClearLinks() => throw new NotImplementedException();

    /// <summary>Why this cannot be saved, in words for the user, or null.</summary>
    public string? Problem => throw new NotImplementedException();
    /// <summary>
    /// Writes the picture, the symbol file and the family links; nothing is half written when one fails.
    /// The family is assigned to this symbol whenever one is picked and the user changed its links.
    /// </summary>
    /// <param name="writePng">Writes the picture as a PNG to a full path.</param>
    public void Save(Action<PixelImage, string> writePng) => throw new NotImplementedException();
}
