// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Particles;

[Serializable, NetSerializable]
public sealed class CMUParticleEffectEvent : EntityEventArgs
{
    public List<ProtoId<ParticleEffectPrototype>> Effects;
    public MapCoordinates Coords;
    public Angle? Direction;

    public Color? Color;

    public TimeSpan? Duration;
    public float? Radius;

    public bool TileTint;

    public float Brightness = 1f;
    public int? Count;
    public Angle? Spread;
    public float? Intensity;

    public NetEntity? Source;

    /// <summary>
    ///     CMU14: burn a fading scorch mark where an energy shot hit a structure, on its face toward
    ///     <see cref="Direction"/> (which points back at the shooter).
    /// </summary>
    public bool Scorch;

    public CMUParticleEffectEvent(
        List<ProtoId<ParticleEffectPrototype>> effects,
        MapCoordinates coords,
        Angle? direction = null,
        Color? color = null,
        TimeSpan? duration = null,
        float? radius = null)
    {
        Effects = effects;
        Coords = coords;
        Direction = direction;
        Color = color;
        Duration = duration;
        Radius = radius;
    }
}

[Serializable, NetSerializable]
public sealed class CMUParticleEffectStopEvent : EntityEventArgs
{
    public NetEntity Source;

    public CMUParticleEffectStopEvent(NetEntity source)
    {
        Source = source;
    }
}

[Serializable, NetSerializable]
public sealed class CMUParticleEffectBatchEvent : EntityEventArgs
{
    public List<NetEntity> Stops;
    public List<CMUParticleEffectEvent> Effects;
    public List<CMUImpactParticles> Impacts;

    public CMUParticleEffectBatchEvent(List<NetEntity> stops, List<CMUParticleEffectEvent> effects, List<CMUImpactParticles> impacts)
    {
        Stops = stops;
        Effects = effects;
        Impacts = impacts;
    }
}
