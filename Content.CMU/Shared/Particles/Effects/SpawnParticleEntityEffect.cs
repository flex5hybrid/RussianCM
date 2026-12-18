// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles.Effects;

/// <summary>
/// Entity effect that spawns a particle effect on the target entity (client-side only).
/// Use this in any EntityEffect[] list instead of dedicated ParticleOn* components.
/// </summary>
public sealed partial class SpawnParticleEffect : EntityEffectBase<SpawnParticleEffect> // CMU14: newer EntityEffect API
{
    [DataField(required: true)]
    public ProtoId<ParticleEffectPrototype> Particle;

    [DataField]
    public Color? ColorOverride;
}
