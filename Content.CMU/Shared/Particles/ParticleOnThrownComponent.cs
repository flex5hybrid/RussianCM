// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Spawns particle while this entity is in flight after being thrown.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleOnThrownComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new();

    [DataField, AutoNetworkedField]
    public Color? ColorOverride;

    [DataField, AutoNetworkedField]
    public bool RequirePrimed;
}
