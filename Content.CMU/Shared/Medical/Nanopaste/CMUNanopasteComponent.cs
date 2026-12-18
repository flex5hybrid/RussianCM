using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Medical.Nanopaste;

/// <summary>
/// CM13 nanopaste: each use repairs a synthetic by <see cref="Heal"/> per damage group (spread over the types it
/// actually has) and spends one tube's worth from the stack.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUNanopasteComponent : Component
{
    [DataField(required: true)]
    public Dictionary<ProtoId<DamageGroupPrototype>, FixedPoint2> Heal = new();

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Items/Medical/ointment_end.ogg");
}
