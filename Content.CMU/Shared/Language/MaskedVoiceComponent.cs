using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Language;

/// <summary>Present while the character's face is concealed. Masking is opt-in for each disguise.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class MaskedVoiceComponent : Component
{
    public override bool SendOnlyToOwner => true;

    [DataField, AutoNetworkedField]
    public bool Enabled;
}

[ByRefEvent]
public readonly record struct FaceCoverageUpdatedEvent(bool Hidden);

[Serializable, NetSerializable]
public sealed class SetMaskedVoiceEvent(bool enabled) : EntityEventArgs
{
    public readonly bool Enabled = enabled;
}
