// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.Particles;
using Content.Shared.Body.Components;
using Content.Shared.Gibbing;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Particles;

public sealed partial class GibMistParticleSystem : EntitySystem
{
    [Dependency] private ParticleBloodColorSystem _bloodColor = default!;
    [Dependency] private CMUParticleEffectSystem _particleEffects = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly ProtoId<ParticleEffectPrototype> Mist = "CMUGibBloodCloud";
    private static readonly ProtoId<ParticleEffectPrototype> Chunks = "CMUGibChunks";

    public override void Initialize()
    {
        base.Initialize();
        // CMU14: BodySystem already owns Body + BeingGibbed, so this hooks the bloodstream instead.
        SubscribeLocalEvent<BloodstreamComponent, BeingGibbedEvent>(OnGibbed);
    }

    private void OnGibbed(Entity<BloodstreamComponent> ent, ref BeingGibbedEvent args)
    {
        if (!_bloodColor.TryGetBloodColor(ent, out var color))
            color = Color.Red;

        var coords = _transform.GetMapCoordinates(ent);
        var ev = new CMUParticleEffectEvent(new List<ProtoId<ParticleEffectPrototype>> { Mist, Chunks }, coords, color: color);
        _particleEffects.PlayPvs(ev);
    }
}
