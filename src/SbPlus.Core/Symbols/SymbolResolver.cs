using System.Text.RegularExpressions;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>How one component is drawn and connected, after all rules are applied.</summary>
public readonly record struct ComponentStyle(string Symbol, SnapMode Snap, double RunIn);

/// <summary>
/// Picks the symbol, snap mode and run-in for a node: user rules first, then an explicit
/// category shape override (a shape other than the usual one asks for a plain node), then the built-in map from
/// part type, family/type name, role and category.
/// </summary>
public static class SymbolResolver
{
    /// <summary><see cref="SysNode.Metadata"/> key: the Revit family name.</summary>
    public const string FamilyKey = "Family";

    /// <summary><see cref="SysNode.Metadata"/> key: the Revit <c>PartType</c> name of a fitting or accessory.</summary>
    public const string PartTypeKey = "PartType";

    /// <summary><see cref="SysNode.Metadata"/> key: path of a picture file holding the Revit type image.</summary>
    public const string TypeImageKey = "TypeImageFile";

    /// <summary>
    /// <see cref="SysNode.Metadata"/> key: <see cref="EdgeEndpoint.ConnectorId"/> of the larger end of
    /// a transition, or of the end of a takeoff that sits on the duct.
    /// </summary>
    public const string WideConnectorKey = "WideConnector";

    /// <summary>Whether a metadata key only serves the drawing and means nothing to the user.</summary>
    public static bool IsInternal(string key) => key is TypeImageKey or WideConnectorKey;

    public static ComponentStyle Resolve(SysNode node, DisciplineSettings settings, SymbolCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(settings);
        catalog ??= SymbolCatalog.BuiltIn;

        string? symbol = null;
        SnapMode? snap = null;
        double? runIn = null;
        foreach (var rule in settings.ComponentRules)
        {
            if (!Matches(rule, node)) continue;
            // A rule naming a symbol that no longer exists must not blank the component out.
            if (rule.Symbol is not null && catalog.Contains(rule.Symbol)) symbol ??= rule.Symbol;
            snap ??= rule.Snap;
            runIn ??= rule.RunIn;
        }

        if (symbol is null && node.Category is not null
            && settings.CategoryOverrides.TryGetValue(node.Category, out var over) && over.Shape is { } shape
            // Asking for the shape the node has anyway changes nothing, so it must not cost it its symbol.
            && shape != NodeSymbolCatalog.Get(node.Kind).Shape)
            symbol = nameof(SymbolKind.Plain);

        return new ComponentStyle(
            symbol ?? BuiltIn(node).ToString(),
            snap ?? settings.Snap,
            SanitizeRunIn(runIn ?? settings.RunInLength));
    }

    /// <summary>The symbol for a node when no user setting applies.</summary>
    public static SymbolKind BuiltIn(SysNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var text = $"{Meta(node, FamilyKey)} {node.Name}";
        var category = node.Category ?? "";

        return node.Kind switch
        {
            NodeKind.Segment => SymbolKind.Run,
            NodeKind.Junction or NodeKind.InlineComponent => Fitting(node, text),
            NodeKind.Terminal => Terminal(category, text),
            NodeKind.Equipment => EquipmentSymbol(node, text),
            NodeKind.Apparatus => Has(category, "Duct") ? DuctAccessory(text)
                : Has(category, "Pipe") ? PipeAccessory(node, text)
                : EquipmentSymbol(node, text),
            _ => SymbolKind.Plain,
        };
    }

    private static SymbolKind Fitting(SysNode node, string text)
    {
        var fitting = AnyFitting(node, text);
        if (!Has(node.Category ?? "", "Duct")) return fitting;
        return fitting switch
        {
            SymbolKind.Elbow => SymbolKind.DuctElbow,
            SymbolKind.Tee => SymbolKind.DuctTee,
            SymbolKind.Cross => SymbolKind.DuctCross,
            SymbolKind.Union => SymbolKind.DuctUnion,
            SymbolKind.Cap => SymbolKind.DuctCap,
            // A takeoff is a fitting of its own beside the dot that marks where the duct is tapped.
            SymbolKind.Junction when node.Kind == NodeKind.InlineComponent => SymbolKind.Takeoff,
            _ => fitting,
        };
    }

    private static SymbolKind AnyFitting(SysNode node, string text)
    {
        // Virtual tap junctions belong to the pipe/duct itself, not to a fitting.
        if (node.Metadata.ContainsKey("TapIndex")) return SymbolKind.Junction;

        var part = Meta(node, PartTypeKey);
        var byPart = part switch
        {
            "Elbow" => SymbolKind.Elbow,
            "Tee" or "LateralTee" or "Wye" or "Pants" => SymbolKind.Tee,
            "Cross" or "LateralCross" => SymbolKind.Cross,
            "Transition" => SymbolKind.Reducer,
            "Cap" => SymbolKind.Cap,
            "Union" or "PipeFlange" or "Offset" => SymbolKind.Union,
            _ => (SymbolKind?)null,
        };
        if (byPart is { } known) return known;
        if (part is not null && (part.StartsWith("Tap", StringComparison.Ordinal)
            || part.StartsWith("Spud", StringComparison.Ordinal)))
            return SymbolKind.Junction;

        if (Has(text, "takeoff", "take-off")) return SymbolKind.Junction;
        if (Has(text, "endcap", "end cap")) return SymbolKind.Cap;
        if (Has(text, "elbow", "bend")) return SymbolKind.Elbow;
        if (Has(text, "transition", "reducer", "increaser")) return SymbolKind.Reducer;
        if (Has(text, "union", "coupling", "flange")) return SymbolKind.Union;
        if (Has(text, "wye", "lateral") || TeeWord.IsMatch(text)) return SymbolKind.Tee;
        return node.Kind == NodeKind.Junction ? SymbolKind.Junction : SymbolKind.Union;
    }

    private static SymbolKind PipeAccessory(SysNode node, string text)
    {
        if (node.Role == NodeRole.Pump || Has(text, "pump")) return SymbolKind.Pump;
        if (Has(text, "strainer")) return SymbolKind.Strainer;
        if (Has(text, "check", "non-return", "backflow")) return SymbolKind.CheckValve;
        if (Has(text, "3-way", "3 way", "three-way", "three way", "mixing valve", "diverting"))
            return SymbolKind.ThreeWayValve;
        if (Has(text, "relief", "safety")) return SymbolKind.ReliefValve;
        if (Has(text, "balanc", "circuit setter")) return SymbolKind.BalancingValve;
        if (Has(text, "control", "actuat", "motorized", "motorised", "solenoid", "reducing"))
            return SymbolKind.ControlValve;
        if (Has(text, "butterfly")) return SymbolKind.ButterflyValve;
        if (Has(text, "globe")) return SymbolKind.GlobeValve;
        if (Has(text, "ball")) return SymbolKind.BallValve;
        if (Has(text, "valve")) return SymbolKind.GateValve;
        if (Has(text, "thermo", "temperature")) return SymbolKind.TemperatureInstrument;
        if (Has(text, "pressure", "gauge", "gage")) return SymbolKind.PressureInstrument;
        if (MeterWord.IsMatch(text)) return SymbolKind.FlowMeter;
        return Meta(node, PartTypeKey)?.StartsWith("Valve", StringComparison.Ordinal) == true
            ? SymbolKind.GateValve
            : SymbolKind.Accessory;
    }

    private static SymbolKind DuctAccessory(string text)
    {
        if (Has(text, "detector")) return SymbolKind.Accessory;
        if (Has(text, "smoke")) return Has(text, "fire") ? SymbolKind.FireSmokeDamper : SymbolKind.SmokeDamper;
        if (Has(text, "fire")) return SymbolKind.FireDamper;
        if (Has(text, "backdraft", "back draft", "back-draft")) return SymbolKind.BackdraftDamper;
        if (Has(text, "damper"))
        {
            return Has(text, "motor", "control", "actuat") && !Has(text, "volume control")
                ? SymbolKind.MotorizedDamper
                : SymbolKind.Damper;
        }

        if (Has(text, "vav", "terminal unit", "terminalunit")) return SymbolKind.VavBox;
        if (Has(text, "coil")) return SymbolKind.Coil;
        return SymbolKind.Accessory;
    }

    private static SymbolKind Terminal(string category, string text)
    {
        if (Has(category, "Sprinkler")) return SymbolKind.Sprinkler;
        // Lights, outlets and the like are terminals of a circuit, not of a duct.
        if (Has(category, "Electrical", "Lighting", "Device")) return SymbolKind.Plain;
        if (!Has(text, "supply") && Has(text, "return", "exhaust", "extract", "grille"))
            return SymbolKind.ReturnGrille;
        return SymbolKind.SupplyDiffuser;
    }

    private static SymbolKind EquipmentSymbol(SysNode node, string text)
    {
        if (node.Role == NodeRole.Pump || Has(text, "pump") && !Has(text, "heat pump")) return SymbolKind.Pump;
        if (Has(text, "chiller")) return SymbolKind.Chiller;
        if (Has(text, "boiler")) return SymbolKind.Boiler;
        if (Has(text, "cooling tower", "coolingtower")) return SymbolKind.CoolingTower;
        if (Has(text, "exchanger")) return SymbolKind.HeatExchanger;
        if (Has(text, "vav", "terminal unit", "terminalunit")) return SymbolKind.VavBox;
        if (Has(text, "ahu", "air handl", "airhandl", "fan coil", "fancoil", "rooftop"))
            return SymbolKind.AirHandler;
        if (Has(text, "tank", "separator", "vessel")) return SymbolKind.Tank;
        if (Has(text, "coil")) return SymbolKind.Coil;
        if (FanWord.IsMatch(text)) return SymbolKind.Fan;
        return SymbolKind.Plain;
    }

    private static bool Matches(ComponentRule rule, SysNode node)
    {
        var match = rule.Match?.Trim();
        if (match is null or "") return false;
        return Has(node.Category ?? "", match) || Has(node.Name ?? "", match)
            || Has(Meta(node, FamilyKey) ?? "", match) || Has(Meta(node, PartTypeKey) ?? "", match);
    }

    private static double SanitizeRunIn(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 200) : 0;

    private static string? Meta(SysNode node, string key) =>
        node.Metadata.TryGetValue(key, out var value) ? value?.ToString() : null;

    private static bool Has(string text, params string[] words)
    {
        foreach (var word in words)
        {
            if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    // Family names run words together ("ExhaustFan_2") or separate them with underscores, so
    // \b is not enough; these only refuse a hit inside a longer lower-case word.
    private static readonly Regex TeeWord = new("(?<![A-Za-z])[Tt]ee(?![a-z])|(?<=[a-z])Tee(?![a-z])|TEE", RegexOptions.Compiled);

    private static readonly Regex FanWord = new("(?<![A-Za-z])[Ff]an(?![a-z])|(?<=[a-z])Fan(?![a-z])|FAN", RegexOptions.Compiled);

    private static readonly Regex MeterWord = new("(?<!dia|para|peri)meter", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
}
