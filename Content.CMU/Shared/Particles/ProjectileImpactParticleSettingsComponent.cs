// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

[RegisterComponent]
[Access(typeof(ProjectileImpactParticleSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class ProjectileImpactParticleSettingsComponent : Component
{
    [DataField]
    public float ReferenceDamage = 40;

    [DataField]
    public float MinIntensity = 0.5f;

    [DataField]
    public float MaxIntensity = 1.6f;

    [DataField]
    public ProtoId<ParticleEffectPrototype>? MetalDebris;

    [DataField]
    public HashSet<ProtoId<DamageModifierSetPrototype>> MetalModifierSets = new();

    /// <summary>
    /// CMU14: whether bullet and melee hits on mobs spray blood. Off in CMU; energy sparks off mobs still play.
    /// </summary>
    [DataField]
    public bool MobHitBlood = true;
}
