// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

[DataDefinition]
public sealed partial class ExplosionParticleTier
{
    [DataField]
    public float MinPower;

    [DataField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new();

    /// <summary>
    /// Played instead of <see cref="Effects"/> when epicenter is water.
    /// </summary>
    [DataField]
    public List<ProtoId<ParticleEffectPrototype>> WaterEffects = new();

    /// <summary>
    /// Played instead of <see cref="Effects"/> when epicenter tile matches one of the surfaces.
    /// </summary>
    [DataField]
    public List<ExplosionParticleSurface> Surfaces = new();

    /// <summary>
    /// Played alongside <see cref="Effects"/>, tinted with the avrg color of the epicenter tile.
    /// </summary>
    [DataField]
    public List<ExplosionParticleTileColorEffect> TileColorEffects = new();

    [DataField]
    public List<ExplosionParticleDirectionalEffect> DirectionalEffects = new();

    [DataField]
    public EntProtoId? Flash;
}
