// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Particles;

[DataDefinition]
public sealed partial class ExplosionParticleSurface
{
    [DataField(required: true)]
    public List<ProtoId<ContentTileDefinition>> Tiles = new();

    [DataField]
    public List<ProtoId<ParticleEffectPrototype>> Effects = new();
}
