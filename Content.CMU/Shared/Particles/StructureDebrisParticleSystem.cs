// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.Weapons.LaserBeam;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Robust.Shared.Prototypes;

using Content.Shared.Damage.Systems;

namespace Content.Shared.CMU14.Particles;

public sealed partial class StructureDebrisParticleSystem : EntitySystem
{
    [Dependency] private CMUParticleEffectSystem _particleEffects = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly ProtoId<ParticleEffectPrototype> HitSmoke = "CMUImpactSmoke";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ParticleDebrisComponent, DamageChangedEvent>(OnDamageChanged);
    }

    private void OnDamageChanged(Entity<ParticleDebrisComponent> ent, ref DamageChangedEvent args)
    {
        if (ent.Comp.Effect is not { } debris ||
            !args.DamageIncreased ||
            args.Origin is not { } origin ||
            origin == ent.Owner ||
            (args.Tool is { } tool && HasComp<ProjectileComponent>(tool)))
        {
            return;
        }

        var coords = _transform.GetMapCoordinates(ent);
        Angle? direction = null;
        if (TryComp(origin, out TransformComponent? originXform))
        {
            var diff = _transform.GetWorldPosition(originXform) - coords.Position;
            if (diff.LengthSquared() > 0.0001f)
                direction = diff.ToAngle();
        }

        // CMU14: laser, plasma and gauss hits burn and spark instead of chipping
        if (args.Tool is { } shot && TryGetEnergyImpact(shot, out var effects, out var scorch))
        {
            _particleEffects.PlayPvs(new CMUParticleEffectEvent(effects, coords, direction) { Scorch = scorch });
            return;
        }

        var effectList = new List<ProtoId<ParticleEffectPrototype>> { debris };
        if (ent.Comp.HitSmoke) // CMU14: trees chip wood without smoke
            effectList.Add(HitSmoke);

        var ev = new CMUParticleEffectEvent(effectList, coords, direction);
        if (_particleEffects.IsPredictedMeleeDamage(ent, origin, args.Tool))
            _particleEffects.PlayPredicted(ev, origin);
        else
            _particleEffects.PlayPvs(ev);
    }

    /// <summary>CMU14: the heat effects of an energy shot, or false for anything that should throw debris.</summary>
    public bool TryGetEnergyImpact(EntityUid shot, out List<ProtoId<ParticleEffectPrototype>> effects, out bool scorch)
    {
        // a laser beam already burns its own scorch mark at the hit point
        var laser = HasComp<CMULaserBeamComponent>(shot);
        if (TryComp(shot, out CMUEnergyImpactComponent? energy))
        {
            effects = energy.Effects;
            scorch = energy.Scorch && !laser;
            return true;
        }

        effects = CMUEnergyImpactComponent.DefaultEffects;
        scorch = false;
        return laser;
    }
}
