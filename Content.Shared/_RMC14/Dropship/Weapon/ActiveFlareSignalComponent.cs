using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Dropship.Weapon;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedDropshipWeaponSystem))]
public sealed partial class ActiveFlareSignalComponent : Component
{
    [DataField, AutoNetworkedField]
    public string? Abbreviation;

    // CMU14: List, not Queue. Generated component state copies only List/Dictionary/HashSet; a Queue
    // was shared with the client's stored server state, so predicted changes survived rollback.
    [DataField, AutoNetworkedField]
    public List<NetCoordinates> LastCoordinates = new();

    [DataField, AutoNetworkedField]
    public string? CreatorFaction;

    [DataField, AutoNetworkedField]
    public TimeSpan StartTrackingFrom;
}
