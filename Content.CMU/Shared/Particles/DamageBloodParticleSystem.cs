// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Synth;
using Content.Shared.CMU14.Mobs;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Particles;

public sealed partial class DamageBloodParticleSystem : EntitySystem
{
    [Dependency] private ParticleBloodColorSystem _bloodColor = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private CMUParticleEffectSystem _particleEffects = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private ProjectileImpactParticleSystem _projectileImpact = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private StructureDebrisParticleSystem _structureDebris = default!; // CMU14

    private static readonly ProtoId<DamageGroupPrototype> BruteGroup = "Brute";


    public override void Initialize()
    {
        base.Initialize();
        // CMU14: MobState + DamageChanged has one owner, so this takes the CMU relay's broadcast.
        SubscribeLocalEvent<CMUMobDamageChangedEvent>(OnMobDamageChanged);
    }

    private void OnMobDamageChanged(ref CMUMobDamageChangedEvent ev)
    {
        var ent = ev.Mob;
        var args = ev.Args;
        if (!args.DamageIncreased ||
            args.DamageDelta is not { } delta ||
            args.Origin is not { } origin ||
            origin == ent.Owner)
        {
            return;
        }

        // CMU14: laser, plasma and gauss hitscans pass their shot as the damage tool, and burn with sparks and embers
        // instead of spraying blood.
        if (args.Tool is { } shot && _structureDebris.TryGetEnergyImpact(shot, out var effects, out _))
        {
            // a synthetic bleeds its white blood instead, like a human bleeds red to a bullet
            if (HasComp<SynthComponent>(ent) && _projectileImpact.MobHitBlood() && _bloodColor.TryGetHitBloodColor(ent, out var synthBlood))
            {
                PlayBlood(ent, origin, delta.GetTotal(), synthBlood, false);
                return;
            }

            PlayEnergySparks(ent, origin, effects);
            return;
        }

        if ((args.Tool is { } projectile && HasComp<ProjectileComponent>(projectile)) ||
            !_projectileImpact.MobHitBlood() || // CMU14
            !_prototype.TryIndex(BruteGroup, out var brute) ||
            !_bloodColor.TryGetHitBloodColor(ent, out var blood))
        {
            return;
        }

        var bruteDamage = FixedPoint2.Zero;
        foreach (var type in brute.DamageTypes)
        {
            if (delta.DamageDict.TryGetValue(type, out var amount) && amount > 0)
                bruteDamage += amount;
        }

        if (bruteDamage <= 0)
            return;

        var predicted = _particleEffects.IsPredictedMeleeDamage(ent, origin, args.Tool);
        PlayBlood(ent, origin, bruteDamage, blood, predicted);
    }

    public void PlayBlood(EntityUid target, EntityUid? origin, FixedPoint2 damage, Color blood, bool predicted)
    {
        if (!_projectileImpact.TryGetIntensity(damage, out var intensity))
            return;

        if (_net.IsClient && (!predicted || origin != _player.LocalEntity || !_timing.IsFirstTimePredicted))
            return;

        var coords = _transform.GetMapCoordinates(target);
        var direction = _random.NextAngle();
        if (TryComp(origin, out TransformComponent? originXform))
        {
            var diff = coords.Position - _transform.GetWorldPosition(originXform);
            if (diff.LengthSquared() > 0.0001f)
                direction = diff.ToAngle();
        }

        ICommonSession? excluded = null;
        if (_net.IsServer && predicted && origin != null)
            _player.TryGetSessionByEntity(origin.Value, out excluded);

        _particleEffects.PlayImpact(new CMUImpactParticles(coords, direction, blood, null, intensity), excluded);
    }

    /// <summary>CMU14: sparks and embers off an energy burn, thrown back toward the shooter.</summary>
    public void PlayEnergySparks(EntityUid target, EntityUid origin, List<ProtoId<ParticleEffectPrototype>> effects)
    {
        if (_net.IsClient)
            return;

        var coords = _transform.GetMapCoordinates(target);
        var direction = _random.NextAngle();
        if (TryComp(origin, out TransformComponent? originXform))
        {
            var diff = _transform.GetWorldPosition(originXform) - coords.Position;
            if (diff.LengthSquared() > 0.0001f)
                direction = diff.ToAngle();
        }

        _particleEffects.PlayPvs(new CMUParticleEffectEvent(effects, coords, direction));
    }
}
