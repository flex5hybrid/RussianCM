// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

[DataDefinition]
public sealed partial class ExplosionParticleTileColorEffect
{
    [DataField(required: true)]
    public ProtoId<ParticleEffectPrototype> Effect;

    [DataField]
    public float Brightness = 1f;

    [DataField]
    public Color Fallback = Color.White;
}
