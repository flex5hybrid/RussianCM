// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Particles;

/// <param name="Direction">Direction hit travelled in</param>
/// <param name="Blood">Set when mob hit.</param>
/// <param name="Debris">Material debris thrown off target.</param>
/// <param name="Intensity">Scales particle count & size, from the hits damage.</param>
/// <param name="Projectile">Set when the projectile has <see cref="ParticleProjectileImpactComponent"/>, replacing default.</param>
/// <param name="HitMob">Whether a mob was hit.</param>
[Serializable, NetSerializable]
public readonly record struct CMUImpactParticles(
    MapCoordinates Coords,
    Angle Direction,
    Color? Blood,
    ProtoId<ParticleEffectPrototype>? Debris,
    float Intensity,
    EntProtoId? Projectile = null,
    bool HitMob = false,
    bool NoSmoke = false); // CMU14: debris only, no impact smoke or flash (trees)
