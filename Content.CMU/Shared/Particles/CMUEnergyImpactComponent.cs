using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

/// <summary>
/// On a hitscan shot (plasma, gauss): where it damages a wall, cade, window or other <see cref="ParticleDebrisComponent"/>
/// structure it throws these heat effects instead of the bullet debris and smoke, and can leave a scorch mark; on a mob
/// (human, xeno) it throws them instead of blood. <see cref="Content.Shared.CMU14.Weapons.LaserBeam.CMULaserBeamComponent"/>
/// shots get the default effects without this, and scorch through their beam.
/// </summary>
[RegisterComponent]
public sealed partial class CMUEnergyImpactComponent : Component
{
    // Not a collection expression: `[..]` into List<T> emits CollectionsMarshal.SetCount, which the client sandbox forbids.
    public static readonly List<ProtoId<ParticleEffectPrototype>> DefaultEffects = new() { "CMUEnergyImpactSparks", "CMULaserImpactEmbers" };

    [DataField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new(DefaultEffects);

    /// <summary>Burn a fading scorch mark on the face of what was hit.</summary>
    [DataField]
    public bool Scorch = true;
}
