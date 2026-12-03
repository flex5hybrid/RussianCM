using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.ColonyFloodlight;

/// <summary>
/// A colony floodlight (CM13 /obj/structure/machinery/colony_floodlight). It has no power of its own: the breaker
/// switch on the same network turns every floodlight on the map on or off.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUColonyFloodlightComponent : Component
{
    /// <summary>Switches and floodlights with the same network on the same map are linked.</summary>
    [DataField, AutoNetworkedField]
    public string Network = "colony";

    [DataField, AutoNetworkedField]
    public bool On;

    /// <summary>
    /// Lit from round start like a standalone floodlight, until a breaker on its network is first thrown; from then on
    /// it follows the breaker like any colony floodlight.
    /// </summary>
    [DataField]
    public bool StartsOn;

    /// <summary>When the pending switch takes effect; CM13 staggers each light by up to five seconds.</summary>
    [DataField]
    public TimeSpan? PendingAt;

    [DataField]
    public bool PendingOn;

    [DataField]
    public TimeSpan MaxDelay = TimeSpan.FromSeconds(5);
}

/// <summary>
/// The breaker switch for colony floodlights (CM13 /obj/structure/machinery/colony_floodlight_switch).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUColonyFloodlightSwitchComponent : Component
{
    [DataField, AutoNetworkedField]
    public string Network = "colony";

    [DataField, AutoNetworkedField]
    public bool On;

    /// <summary>Whether this switch has been thrown this round; standalone lights stop ignoring the network after.</summary>
    [DataField]
    public bool Thrown;

    [DataField]
    public SoundSpecifier ToggleSound = new SoundPathSpecifier("/Audio/Items/deconstruct.ogg");
}

[Serializable, NetSerializable]
public enum CMUColonyFloodlightVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum CMUColonyFloodlightState : byte
{
    Off,
    On,
    NoPower,
}
