using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RuCM.VoiceChat;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PortableRadioComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Civilian;

    [AutoNetworkedField]
    public string Channel = "";
}

[RegisterComponent, NetworkedComponent]
public sealed partial class PortableRadioMountComponent : Component;

[Serializable, NetSerializable]
public sealed class SelectPortableRadioChannelEvent(string channel) : EntityEventArgs
{
    public string Channel { get; } = channel;
}

[Serializable, NetSerializable]
public enum HearingMode : byte { Scout, Guard, Comms }

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ActiveHeadphonesComponent : Component
{
    [DataField, AutoNetworkedField]
    public HearingMode Mode = HearingMode.Comms;

    [AutoNetworkedField]
    public bool Linked = true;
}
