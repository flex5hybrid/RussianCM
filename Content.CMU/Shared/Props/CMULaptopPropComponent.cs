using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Props;

/// <summary>
/// CM13 /obj/structure/prop/server_equipment/laptop with its three looks (closed, off, on) made usable:
/// using it opens or closes the lid, and the alt verb switches an open laptop on or off. Closing it switches it off.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMULaptopPropComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Open;

    [DataField, AutoNetworkedField]
    public bool On;

    [DataField]
    public SoundSpecifier? LidSound = new SoundPathSpecifier("/Audio/Items/pen_click.ogg");

    [DataField]
    public SoundSpecifier? PowerSound = new SoundPathSpecifier("/Audio/Machines/button.ogg");
}

[Serializable, NetSerializable]
public enum CMULaptopPropVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum CMULaptopPropState : byte
{
    Closed,
    Off,
    On,
}
