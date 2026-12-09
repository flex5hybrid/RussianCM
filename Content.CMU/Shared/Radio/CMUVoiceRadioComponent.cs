using Content.Shared.Radio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Radio;

/// <summary>A portable radio that can be used in a hand or on worn armor.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUVoiceRadioComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Powered = true;

    [DataField, AutoNetworkedField]
    public ProtoId<RadioChannelPrototype>? SelectedChannel;

    /// <summary>Preset channels on radios that do not use an encryption key holder.</summary>
    [DataField, AutoNetworkedField]
    public HashSet<ProtoId<RadioChannelPrototype>> FixedChannels = new();

    [DataField]
    public bool Military = true;

    [DataField]
    public bool ReplaceHeadsetSprite;
}
