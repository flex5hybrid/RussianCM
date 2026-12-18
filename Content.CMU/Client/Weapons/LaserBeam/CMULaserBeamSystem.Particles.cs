using System.Numerics;
using Content.Client.CMU14.Particles;
using Content.Shared.CMU14.Particles;
using Content.Shared.CMU14.Weapons.LaserBeam;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Weapons.LaserBeam;

/// <summary>
/// Heat particles for the laser beam: heat motes rising off the beam as its front passes, and embers where it burns
/// into a wall. Client-only, through the CMU particle system.
/// </summary>
public sealed partial class CMULaserBeamSystem
{
    [Dependency] private ParticleSystem _particles = default!;

    private static readonly ProtoId<ParticleEffectPrototype> HeatMotes = "CMULaserHeatMotes";
    private static readonly ProtoId<ParticleEffectPrototype> ImpactEmbers = "CMULaserImpactEmbers";

    /// <summary>Tiles between heat mote puffs along the beam.</summary>
    private const float MoteSpacing = 0.6f;

    private void SpawnBeamParticles(MapId mapId, Vector2 start, Vector2 direction, float distance, CMULaserBeamVisuals beam, float travelMs)
    {
        var forward = direction.ToAngle();

        for (var along = 0.8f; along < distance; along += MoteSpacing)
        {
            var at = along;
            After(travelMs * at / distance, () => Emit(HeatMotes, new MapCoordinates(start + direction * at, mapId), forward));
        }

        if (beam.HitSolid)
            After(travelMs, () => Emit(ImpactEmbers, new MapCoordinates(start + direction * distance, mapId), forward + Angle.FromDegrees(180)));
    }

    /// <summary>Emits along a world direction; the particle system turns it into its screen-space emit angle.</summary>
    private void Emit(ProtoId<ParticleEffectPrototype> effect, MapCoordinates coords, Angle worldDirection)
    {
        // A piece waiting on the beam front can outlive its map.
        if (!_map.MapExists(coords.MapId))
            return;

        _particles.CreateParticle(effect, coords, worldDirection);
    }
}
