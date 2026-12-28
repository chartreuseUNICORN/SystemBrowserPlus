namespace SbPlus.Core.Symbols;

/// <summary>The schematic symbols a component can be drawn with. Names are saved in settings.json.</summary>
public enum SymbolKind
{
    /// <summary>No symbol: the labelled box/ellipse the node would have had anyway.</summary>
    Plain,

    // Runs and fittings
    Run,
    Junction,
    Elbow,
    Tee,
    Cross,
    Reducer,
    Union,
    /// <summary>A joint that only makes the pipe longer: a coupling, a pair of flanges, an offset.</summary>
    Coupling,
    Cap,
    Trap,
    Cleanout,

    // Valves and pipe accessories
    GateValve,
    BallValve,
    GlobeValve,
    ButterflyValve,
    CheckValve,
    ControlValve,
    BalancingValve,
    ReliefValve,
    ThreeWayValve,
    Strainer,
    FlowMeter,
    TemperatureInstrument,
    PressureInstrument,
    Accessory,

    // Equipment
    Pump,
    Fan,
    Chiller,
    Boiler,
    CoolingTower,
    HeatExchanger,
    Coil,
    Tank,
    AirHandler,
    VavBox,
    /// <summary>Mechanical equipment that nothing says more about.</summary>
    Equipment,

    // Duct
    DuctElbow,
    DuctTee,
    DuctCross,
    DuctUnion,
    DuctCap,
    Takeoff,
    Damper,
    MotorizedDamper,
    BackdraftDamper,
    FireDamper,
    SmokeDamper,
    FireSmokeDamper,
    SupplyDiffuser,
    ReturnGrille,
    Sprinkler,

    // Electrical
    /// <summary>A panel or switchboard, drawn with its main, bus and circuits by <see cref="Switchboard"/>.</summary>
    Switchboard,
    CircuitBreaker,
    CircuitBreakerSquare,
    Lugs,
    DisconnectSwitch,
    TransferSwitch,
    Transformer,
    Generator,
}
