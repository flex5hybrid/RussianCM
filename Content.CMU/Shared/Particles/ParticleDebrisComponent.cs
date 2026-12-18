// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Debris thrown when projectile hits entity.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(StructureDebrisParticleSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleDebrisComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<ParticleEffectPrototype>? Effect;

    /// <summary>CMU14: whether hits also puff impact smoke (and a bullet's impact flash). Off for trees.</summary>
    [DataField, AutoNetworkedField]
    public bool HitSmoke = true;
}
