using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Tools;

/// <summary>
///     CM13 welding kit (/obj/item/tool/weldpack): using a welder on it refills the welder from <see cref="Solution"/>,
///     but a lit welder sets it off half the time.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUWeldpackComponent : Component
{
    [DataField]
    public string Solution = "tank";

    /// <summary>Chance a lit welder sets the kit off instead of refilling.</summary>
    [DataField]
    public float LitExplodeChance = 0.5f;

    /// <summary>Dealt to the kit when a lit welder sets it off; enough to reach its Destructible explosion.</summary>
    [DataField]
    public DamageSpecifier LitExplodeDamage = new() { DamageDict = { ["Heat"] = 100 } };

    /// <summary>Examine line once the kit has taken damage.</summary>
    [DataField]
    public LocId DamagedExamine = "cmu-weldpack-examine-damaged";

    [DataField]
    public LocId IntactExamine = "cmu-weldpack-examine-intact";
}
