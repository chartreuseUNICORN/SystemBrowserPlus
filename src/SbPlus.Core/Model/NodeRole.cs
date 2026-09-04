namespace SbPlus.Core.Model;

/// <summary>
/// The role a node plays in a process/hydronic loop. Used to drive layer
/// constraints in the ProcessLoop layout.
/// </summary>
public enum NodeRole
{
    /// <summary>Role is unknown or not applicable.</summary>
    None,

    /// <summary>Boiler / chiller / heat exchanger — the source of the loop.</summary>
    HeatTransfer,

    /// <summary>Circulating equipment (pumps).</summary>
    Pump,

    /// <summary>Served equipment: coils, terminal units.</summary>
    Load,
}
