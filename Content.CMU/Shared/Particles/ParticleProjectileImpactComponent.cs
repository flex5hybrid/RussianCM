// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// Replaces the default impact, blood & debris particles when this projectile hits something.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(ProjectileImpactParticleSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class ParticleProjectileImpactComponent : Component
{
    [DataField, AutoNetworkedField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new();

    [DataField, AutoNetworkedField]
    public List<ProtoId<ParticleEffectPrototype>> SurfaceEffects = new();

    [DataField, AutoNetworkedField]
    public Color? Color;
}
