using System.Text.RegularExpressions;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>How one component is drawn and connected, after all rules are applied.</summary>
public readonly record struct ComponentStyle(string Symbol, SnapMode Snap, double RunIn);

/// <summary>
/// Picks the symbol, snap mode and run-in for a node: user rules first, then the
/// built-in map from part type, family/type name, role and category. What none of these recognise is
/// drawn as a labelled box, in every discipline, and never as some other component. The shape set for a category
/// only shapes components without a symbol; a rule with the symbol Plain takes a symbol away.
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

    /// <summary>
    /// <see cref="SysNode.Metadata"/> key: the Revit <c>DuctSystemType</c> name of the duct
    /// connector of an air terminal.
    /// </summary>
    public const string AirSystemKey = "AirSystem";

    /// <summary><see cref="SysNode.Metadata"/> key: the Revit family type name.</summary>
    public const string FamilyTypeKey = "FamilyType";

    /// <summary><see cref="SysNode.Metadata"/> key: line colour of the category in Object Styles, "#RRGGBB".</summary>
    public const string StyleOutlineKey = "StyleOutline";

    /// <summary><see cref="SysNode.Metadata"/> key: colour of the category's material in Object Styles, "#RRGGBB".</summary>
    public const string StyleFillKey = "StyleFill";

    /// <summary><see cref="SysNode.Metadata"/> key: the text of the <see cref="EmbeddedSymbol"/> its family type carries.</summary>
    public const string EmbeddedSymbolKey = "EmbeddedSymbol";

    /// <summary>The user's link between this component's family and a symbol, or null.</summary>
    internal static FamilyLink? LinkOf(SysNode node, SymbolCatalog catalog) =>
        Meta(node, FamilyKey) is { } family ? catalog.Links.Find(family, Meta(node, FamilyTypeKey)) : null;

    /// <summary>Whether a metadata key only serves the drawing and means nothing to the user.</summary>
    public static bool IsInternal(string key) => key is TypeImageKey or WideConnectorKey or AirSystemKey
        or FamilyTypeKey or StyleOutlineKey or StyleFillKey or EmbeddedSymbolKey or ShownFittings.Key;

    public static ComponentStyle Resolve(SysNode node, DisciplineSettings settings, SymbolCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(settings);
        catalog ??= SymbolCatalog.BuiltIn;

        SnapMode? snap = null;
        double? runIn = null;
        foreach (var rule in settings.ComponentRules)
        {
            if (!Matches(rule, node)) continue;
            snap ??= rule.Snap;
            runIn ??= rule.RunIn;
        }

        return new ComponentStyle(
            UserSymbol(node, settings, catalog) ?? BuiltIn(node).ToString(),
            snap ?? settings.Snap,
            SanitizeRunIn(runIn ?? settings.RunInLength));
    }

    /// <summary>Whether the user gave this component a symbol, by a family link or by a rule. Plain takes one away.</summary>
    internal static bool HasUserSymbol(SysNode node, DisciplineSettings settings, SymbolCatalog? catalog)
    {
        catalog ??= SymbolCatalog.BuiltIn;
        return UserSymbol(node, settings, catalog) is { } symbol
            && !symbol.Equals(nameof(SymbolKind.Plain), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The family link names one family, so it says more than a rule that matches part of a name.
    /// A symbol that no longer exists must not blank the component out.</summary>
    private static string? UserSymbol(SysNode node, DisciplineSettings settings, SymbolCatalog catalog) =>
        LinkOf(node, catalog)?.Symbol is { } linked && catalog.Contains(linked) ? linked
            : settings.ComponentRules.FirstOrDefault(r => r.Symbol is not null && catalog.Contains(r.Symbol) && Matches(r, node))?.Symbol;

    /// <summary>The symbol for a node when no user setting applies.</summary>
    public static SymbolKind BuiltIn(SysNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var text = $"{Meta(node, FamilyKey)} {node.Name}";
        var category = node.Category ?? "";

        return node.Kind switch
        {
            NodeKind.Panel => ElectricalEquipment(node, text),
            NodeKind.Equipment or NodeKind.Apparatus when Has(category, "Electrical Equipment") => ElectricalEquipment(node, text),
            NodeKind.Segment => SymbolKind.Run,
            NodeKind.Junction or NodeKind.InlineComponent => Fitting(node, text),
            NodeKind.Terminal => Terminal(node, category, text),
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
            SymbolKind.Union or SymbolKind.Coupling => SymbolKind.DuctUnion,
            SymbolKind.Cap => SymbolKind.DuctCap,
            // A takeoff is a fitting of its own beside the dot that marks where the duct is tapped.
            SymbolKind.Junction when node.Kind == NodeKind.InlineComponent => SymbolKind.Takeoff,
            _ => fitting,
        };
    }

    /// <summary>What a fitting is, in pipe and in duct alike.</summary>
    internal static SymbolKind FittingKind(SysNode node) => AnyFitting(node, $"{Meta(node, FamilyKey)} {node.Name}");

    private static SymbolKind AnyFitting(SysNode node, string text)
    {
        // Virtual tap junctions belong to the pipe/duct itself, not to a fitting.
        if (node.Metadata.ContainsKey("TapIndex")) return SymbolKind.Junction;

        // Revit has no part type for these; their families are elbows, tees or caps to it.
        if (!Has(node.Category ?? "", "Duct") && node.Kind != NodeKind.Junction)
        {
            if (IsTrap(text)) return SymbolKind.Trap;
            if (IsCleanout(text)) return SymbolKind.Cleanout;
        }

        var part = Meta(node, PartTypeKey);
        var byPart = part switch
        {
            "Elbow" => SymbolKind.Elbow,
            "Tee" or "LateralTee" or "Wye" or "Pants" => SymbolKind.Tee,
            "Cross" or "LateralCross" => SymbolKind.Cross,
            "Transition" => SymbolKind.Reducer,
            "Cap" => SymbolKind.Cap,
            // Couplings are unions to Revit, which puts one between any two lengths of pipe.
            "Union" when !Has(text, "coupling") || Has(text, "union") => SymbolKind.Union,
            "Union" or "PipeFlange" or "PipeMechanicalCoupling" or "Offset" => SymbolKind.Coupling,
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
        if (Has(text, "union")) return SymbolKind.Union;
        if (Has(text, "coupling", "flange")) return SymbolKind.Coupling;
        if (Has(text, "wye", "lateral") || TeeWord.IsMatch(text)) return SymbolKind.Tee;
        // A pipe or duct with branches has no family and is a point on its line. A fitting that nothing
        // is known about gets a box, not the symbol of another fitting.
        return node.Kind == NodeKind.Junction && Meta(node, FamilyKey) is null ? SymbolKind.Junction : SymbolKind.Plain;
    }

    private static bool IsTrap(string text) =>
        TrapWord.IsMatch(text) && !Has(text, "steam", "grease", "primer", "adapter", "adaptor");

    private static bool IsCleanout(string text) =>
        Has(text, "cleanout", "clean-out", "clean out", "clean_out") || CleanoutCode.IsMatch(text);

    private static SymbolKind PipeAccessory(SysNode node, string text)
    {
        if (IsTrap(text)) return SymbolKind.Trap;
        if (IsCleanout(text)) return SymbolKind.Cleanout;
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

    private static SymbolKind Terminal(SysNode node, string category, string text)
    {
        if (Has(category, "Sprinkler")) return SymbolKind.Sprinkler;
        // Lights, outlets and the like are terminals of a circuit, not of a duct.
        if (Has(category, "Electrical", "Lighting", "Device")) return SymbolKind.Plain;
        // The connector knows; the name is a guess, and wrong for a grille that supplies air.
        if (Meta(node, AirSystemKey) is { } air)
        {
            if (air == "SupplyAir") return SymbolKind.SupplyDiffuser;
            if (air is "ReturnAir" or "ExhaustAir") return SymbolKind.ReturnGrille;
        }

        if (!Has(text, "supply") && Has(text, "return", "exhaust", "extract", "grille"))
            return SymbolKind.ReturnGrille;
        return Has(category, "Air Terminal") || Has(text, "supply", "diffuser", "register") ? SymbolKind.SupplyDiffuser : SymbolKind.Plain;
    }

    private static SymbolKind EquipmentSymbol(SysNode node, string text)
    {
        if (node.Role == NodeRole.Pump || Has(text, "pump") && !Has(text, "heat pump")) return SymbolKind.Pump;
        if (Has(text, "chiller")) return SymbolKind.Chiller;
        if (Has(text, "boiler")) return SymbolKind.Boiler;
        if (Has(text, "cooling tower", "coolingtower")) return SymbolKind.CoolingTower;
        if (Has(text, "exchanger")) return SymbolKind.HeatExchanger;
        if (Has(text, "vav", "terminal unit", "terminalunit")) return SymbolKind.VavBox;
        if (Has(text, "ahu", "air handl", "airhandl", "fan coil", "fancoil", "rooftop", "make-up air", "makeup air",
                "heat recovery", "energy recovery", "unit heater", "unit ventilator", "furnace")
            || AirUnitWord.IsMatch(text))
            return SymbolKind.AirHandler;
        // Often a plumbing fixture; a drain that has one is still a drain.
        if (IsCleanout(text) && !Has(text, "drain")) return SymbolKind.Cleanout;
        // The tank of a water closet is part of the fixture; a flush tank by itself is a tank.
        if (Has(text, "tank", "separator", "vessel") && !(Has(node.Category ?? "", "Fixture") && ToiletWord.IsMatch(text))) return SymbolKind.Tank;
        if (Has(text, "coil")) return SymbolKind.Coil;
        if (FanWord.IsMatch(text)) return SymbolKind.Fan;
        return Has(node.Category ?? "", "Mechanical") ? SymbolKind.Equipment : SymbolKind.Plain;
    }

    private static SymbolKind ElectricalEquipment(SysNode node, string text)
    {
        if (Has(text, "transfer switch") || TransferWord.IsMatch(text)) return SymbolKind.TransferSwitch;
        switch (Meta(node, PartTypeKey))
        {
            case "Transformer": return SymbolKind.Transformer;
            case "EquipmentSwitch": return SymbolKind.DisconnectSwitch;
            case "PanelBoard" or "SwitchBoard" or "OtherPanel": return SymbolKind.Switchboard;
        }

        if (Has(text, "transformer", "xfmr")) return SymbolKind.Transformer;
        if (Has(text, "disconnect", "safety switch")) return SymbolKind.DisconnectSwitch;
        if (Has(text, "generator", "genset")) return SymbolKind.Generator;
        if (Has(text, "breaker") && !Has(text, "panel", "board")) return SymbolKind.CircuitBreaker;
        return SymbolKind.Switchboard;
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

    // "P-Trap", "PTrap" and "S-Trap", but not "strap".
    private static readonly Regex TrapWord = new("(?<![A-Za-z])([Pp][ _-]?|[Ss][ _-]|S(?=T))?[Tt]raps?(?![a-z])|(?<=[a-z])Traps?(?![a-z])|(?<![A-Za-z])(P[ _-]?|S[ _-])?TRAPS?(?![A-Za-z])", RegexOptions.Compiled);

    private static readonly Regex ToiletWord = new("closet|toilet|urinal|(?<![a-z])WC(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CleanoutCode = new("(?<![A-Za-z])(FCO|WCO|COTG)(?![A-Za-z])", RegexOptions.Compiled);

    private static readonly Regex FanWord = new("(?<![A-Za-z])[Ff]an(?![a-z])|(?<=[a-z])Fan(?![a-z])|FAN", RegexOptions.Compiled);

    private static readonly Regex AirUnitWord = new("(?<![A-Za-z])(FCU|RTU|MAU|DOAS|ERV|HRV)(?![a-z])", RegexOptions.Compiled);

    private static readonly Regex TransferWord = new("(?<![A-Za-z])(ATS|MTS)(?![A-Za-z])", RegexOptions.Compiled);

    private static readonly Regex MeterWord = new("(?<!dia|para|peri)meter", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
}
