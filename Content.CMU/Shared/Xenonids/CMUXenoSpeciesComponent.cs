using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Xenonids;

/// <summary>
/// Identifies which broad species a xeno-like entity belongs to. The watch window uses this to keep
/// Xenomorphs, Neomorphs, Wendigos and Yautjas from being mixed into one list and filter.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUXenoSpeciesComponent : Component
{
    [DataField]
    public CMUXenoSpecies Species = CMUXenoSpecies.Xenomorph;
}

[Serializable, NetSerializable]
public enum CMUXenoSpecies : byte
{
    Xenomorph,
    Neomorph,
    Predalien,
    Wendigo,
    Yautja,
}
