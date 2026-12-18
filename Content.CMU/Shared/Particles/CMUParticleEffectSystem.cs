// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.Particles.Effects;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.EntityEffects;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Particles;

public sealed partial class CMUParticleEffectSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly List<(CMUParticleEffectEvent Effect, ICommonSession? Excluded)> _pendingEffects = new();
    private readonly List<(NetEntity Source, MapCoordinates Coords)> _pendingStops = new();
    private readonly List<(CMUImpactParticles Impact, ICommonSession? Excluded)> _pendingImpacts = new();
    private readonly Dictionary<ICommonSession, CMUParticleEffectBatchEvent> _bySession = new();

    private (EntityUid Target, EntityUid User, EntityUid Used, GameTick Tick)? _lastMeleeAttack;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TransformComponent, EntityEffectEvent<SpawnParticleEffect>>(OnSpawnParticleEffect); // CMU14: newer EntityEffect API
        SubscribeLocalEvent<DamageableComponent, AttackedEvent>(OnDamageableAttacked);
    }

    private void OnDamageableAttacked(Entity<DamageableComponent> ent, ref AttackedEvent args)
    {
        _lastMeleeAttack = (ent.Owner, args.User, args.Used, _timing.CurTick);
    }

    /// <summary>
    /// Whether damage comes from a melee attack that the attackers client predicts.
    /// </summary>
    public bool IsPredictedMeleeDamage(EntityUid target, EntityUid? origin, EntityUid? tool)
    {
        return _lastMeleeAttack is { } attack &&
               attack.Tick == _timing.CurTick &&
               attack.Target == target &&
               attack.User == origin &&
               attack.Used == tool;
    }

    private void OnSpawnParticleEffect(Entity<TransformComponent> ent, ref EntityEffectEvent<SpawnParticleEffect> args)
    {
        var coords = _transform.GetMapCoordinates(ent.Owner, ent.Comp);
        var effects = new List<ProtoId<ParticleEffectPrototype>> { args.Effect.Particle };
        PlayPvs(new CMUParticleEffectEvent(effects, coords, color: args.Effect.ColorOverride));
    }

    public void PlayPvs(CMUParticleEffectEvent ev)
    {
        if (_net.IsClient)
            return;

        _pendingEffects.Add((ev, null));
    }

    /// <summary>
    /// Queues impact for all session in PVS except <paramref name="excluded"/>
    /// </summary>
    public void PlayImpact(CMUImpactParticles impact, ICommonSession? excluded = null)
    {
        if (_net.IsServer)
        {
            _pendingImpacts.Add((impact, excluded));
            return;
        }

        var impacts = new List<CMUImpactParticles> { impact };
        RaiseLocalEvent(new CMUParticleEffectBatchEvent(new List<NetEntity>(), new List<CMUParticleEffectEvent>(), impacts));
    }

    public void PlayPredicted(CMUParticleEffectEvent ev, EntityUid? user)
    {
        if (_net.IsServer)
        {
            ICommonSession? excluded = null;
            if (user != null)
                _player.TryGetSessionByEntity(user.Value, out excluded);

            _pendingEffects.Add((ev, excluded));
            return;
        }

        if (user != null && user == _player.LocalEntity && _timing.IsFirstTimePredicted)
            RaiseLocalEvent(ev);
    }

    public void StopPredicted(EntityUid source, EntityUid? user)
    {
        var netSource = GetNetEntity(source);
        if (_net.IsServer)
        {
            _pendingEffects.RemoveAll(p => p.Effect.Source == netSource);
            _pendingStops.Add((netSource, _transform.GetMapCoordinates(source)));
            return;
        }

        if (user != null && user == _player.LocalEntity && _timing.IsFirstTimePredicted)
            RaiseLocalEvent(new CMUParticleEffectStopEvent(netSource));
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient || (_pendingEffects.Count == 0 && _pendingStops.Count == 0 && _pendingImpacts.Count == 0))
            return;

        _bySession.Clear();
        foreach (var (source, coords) in _pendingStops)
        {
            foreach (var session in Filter.Pvs(coords).Recipients)
            {
                GetBatch(session).Stops.Add(source);
            }
        }

        foreach (var (effect, excluded) in _pendingEffects)
        {
            foreach (var session in Filter.Pvs(effect.Coords).Recipients)
            {
                if (session == excluded)
                    continue;

                GetBatch(session).Effects.Add(effect);
            }
        }

        foreach (var (impact, excluded) in _pendingImpacts)
        {
            foreach (var session in Filter.Pvs(impact.Coords).Recipients)
            {
                if (session == excluded)
                    continue;

                GetBatch(session).Impacts.Add(impact);
            }
        }

        _pendingStops.Clear();
        _pendingEffects.Clear();
        _pendingImpacts.Clear();
        foreach (var (session, batch) in _bySession)
        {
            RaiseNetworkEvent(batch, session);
        }

        _bySession.Clear();
    }

    private CMUParticleEffectBatchEvent GetBatch(ICommonSession session)
    {
        if (!_bySession.TryGetValue(session, out var batch))
        {
            batch = new CMUParticleEffectBatchEvent(new List<NetEntity>(), new List<CMUParticleEffectEvent>(), new List<CMUImpactParticles>());
            _bySession[session] = batch;
        }

        return batch;
    }
}
