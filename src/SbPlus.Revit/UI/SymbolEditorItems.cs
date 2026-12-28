using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using SbPlus.Core.Symbols;
using SbPlus.Core.Symbols.Editing;

namespace SbPlus.Revit.UI;

/// <summary>What a click on the symbol does.</summary>
public enum EditTool { Select, Line, Arc, Circle, Fill, Text, Port, PickColor }

/// <summary>A loaded family and what it is drawn with.</summary>
public sealed partial class FamilyItemViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>Its symbol, or "Automatic".</summary>
    [ObservableProperty] private string _symbol = "";

    /// <summary>What a screen reader and typing in the list go by.</summary>
    public override string ToString() => $"{Name}, {Symbol}";
}

/// <summary>A symbol the family can have; without a name, the one it gets by itself.</summary>
public sealed record SymbolChoice(string? Name, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A system classification in a list; null stands for any.</summary>
public sealed record PortSystem(string? Value)
{
    public override string ToString() => Value is null ? "Any" : Words(Value);

    /// <summary>"SupplyHydronic" as "Supply Hydronic".</summary>
    public static string Words(string name) => Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
}

/// <summary>An edge port in the list of a connector; null stands for no link.</summary>
public sealed record PortChoice(string? Name)
{
    public override string ToString() => Name ?? "\u26A0 Not linked";
}

/// <summary>One edge port, in the panel for the selected port and in the list of rules.</summary>
public sealed class PortItemViewModel(SymbolEditorViewModel editor, int index) : ObservableObject
{
    private GlyphPort _port;

    /// <summary>Whether a connector of the family goes to it, so that its system and flow are not used.</summary>
    public bool IsLinked { get; private set; }

    public string Name
    {
        get => _port.Name ?? "";
        set => Edit(_port with { Name = value.Trim() });
    }

    public Side Side
    {
        get => _port.Side;
        set => Edit(_port with { Side = value });
    }

    public PortFlow Flow
    {
        get => _port.Flow;
        set => Edit(_port with { Flow = value });
    }

    public PortSystem? System
    {
        get => new(_port.System);
        // A list has no selection for a moment while its entries change.
        set { if (value is not null) Edit(_port with { System = value.Value }); }
    }

    public void Update(GlyphPort port, bool isLinked)
    {
        _port = port;
        IsLinked = isLinked;
        OnPropertyChanged(string.Empty);
    }

    private void Edit(GlyphPort value)
    {
        if (value != _port) editor.EditPort(index, value);
    }
}

/// <summary>One connector of the family and the port it is linked to.</summary>
public sealed class ConnectorItemViewModel : ObservableObject
{
    private readonly SymbolEditorViewModel _editor;
    private readonly int _index;
    private string? _port;

    public ConnectorItemViewModel(SymbolEditorViewModel editor, int index, FamilyConnector connector)
    {
        _editor = editor;
        _index = index;
        Number = connector.Id == FamilyConnector.UnknownId ? index + 1 : connector.Id;
        Label = string.IsNullOrWhiteSpace(connector.Description) ? $"{Number}" : $"{Number} \u00B7 {connector.Description}";
        System = connector.System is null ? "" : PortSystem.Words(connector.System);
        Flow = connector.Flow;
    }

    /// <summary>Its id in Revit, or its place in the list when that is not known.</summary>
    public int Number { get; }
    public string Label { get; }
    public string System { get; }
    public PortFlow Flow { get; }
    public bool IsLinked => _port is not null;

    public PortChoice? Port
    {
        get => new(_port);
        set
        {
            if (value is not null && value.Name != _port) _editor.Link(_index, value.Name);
        }
    }

    public void Update(string? port)
    {
        _port = port;
        OnPropertyChanged(string.Empty);
    }
}
