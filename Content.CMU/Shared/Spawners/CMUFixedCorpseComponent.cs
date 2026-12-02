using Content.Shared.Damage;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Spawners;

/// <summary>
/// Put on a random humanoid corpse setting whose species has a fixed look (Working Joes): the corpse keeps its species'
/// default appearance instead of a random one, loses any ghost role it came with, and is killed outright, since synthetics
/// shrug off most of the stock corpse damage.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUFixedCorpseComponent : Component
{
    /// <summary>Damage dealt on top of the dead threshold so the corpse stays down.</summary>
    [DataField]
    public DamageSpecifier KillDamage = new() { DamageDict = { ["Blunt"] = 10 } };

    /// <summary>Name the corpse gets instead of the random human name the default profile carries.</summary>
    [DataField]
    public LocId? Name;

    /// <summary>Keeps the corpse off every tactical map, so set dressing doesn't show up as a blip.</summary>
    [DataField]
    public bool HideFromTacticalMap = true;
}

/// <summary>
/// A mob placed by mappers as a corpse (a dead facehugger on a lab bench): it dies the moment the map loads and never
/// offers a ghost role.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUSpawnDeadComponent : Component
{
    [DataField]
    public DamageSpecifier KillDamage = new() { DamageDict = { ["Blunt"] = 10 } };
}
