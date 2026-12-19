// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.Particles;
using Content.Shared.Throwing;
using Content.Shared.Trigger;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Particles;

public sealed partial class ParticleOnEventSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private ParticleSystem _particles = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly Dictionary<EntityUid, List<ActiveEmitter>> _thrownEmitters = new();

    public override void Initialize()
    {
        base.Initialize();
        // CMU14: ThrownItemVisualizerSystem owns ThrownItem startup on the client, so trails start on init.
        SubscribeLocalEvent<ThrownItemComponent, ComponentInit>(OnThrownStartup);
        SubscribeLocalEvent<ThrownItemComponent, ComponentRemove>(OnThrownRemove);
        SubscribeLocalEvent<ParticleOnThrownComponent, ComponentShutdown>(OnThrownShutdown);
        SubscribeLocalEvent<ParticleOnMuzzleFlashComponent, CMUMuzzleFlashCreatedEvent>(OnMuzzleFlash);
        SubscribeLocalEvent<CMUParticlesResetEvent>(OnParticlesReset);
    }

    private void OnThrownStartup(Entity<ThrownItemComponent> ent, ref ComponentInit args)
    {
        StartThrownEmitters(ent);
    }

    private void OnParticlesReset(ref CMUParticlesResetEvent args)
    {
        _thrownEmitters.Clear();
        var query = EntityQueryEnumerator<ThrownItemComponent, ParticleOnThrownComponent>();
        while (query.MoveNext(out var uid, out _, out _))
        {
            StartThrownEmitters(uid);
        }
    }

    private void StartThrownEmitters(EntityUid ent)
    {
        if (!TryComp(ent, out ParticleOnThrownComponent? particles))
            return;

        if (particles.RequirePrimed &&
            (!_appearance.TryGetData(ent, TriggerVisuals.VisualState, out TriggerVisualState state) ||
             state != TriggerVisualState.Primed))
        {
            return;
        }

        StopThrownEmitter(ent);

        var emitters = new List<ActiveEmitter>();
        foreach (var effect in particles.Effects)
        {
            StartThrownEmitter(ent, particles, effect, emitters);
        }

        if (emitters.Count > 0)
            _thrownEmitters[ent] = emitters;
    }

    private void StartThrownEmitter(EntityUid uid, ParticleOnThrownComponent particles, ProtoId<ParticleEffectPrototype> effect, List<ActiveEmitter> emitters)
    {
        if (_particles.CreateParticle(effect, uid, particles.ColorOverride) is { } emitter)
            emitters.Add(emitter);
    }

    private void OnThrownRemove(Entity<ThrownItemComponent> ent, ref ComponentRemove args)
        => StopThrownEmitter(ent);

    private void OnThrownShutdown(Entity<ParticleOnThrownComponent> ent, ref ComponentShutdown args)
        => StopThrownEmitter(ent);

    private void StopThrownEmitter(EntityUid uid)
    {
        if (!_thrownEmitters.Remove(uid, out var emitters))
            return;

        foreach (var emitter in emitters)
        {
            _particles.RemoveParticle(emitter);
        }
    }

    private void OnMuzzleFlash(Entity<ParticleOnMuzzleFlashComponent> ent, ref CMUMuzzleFlashCreatedEvent args)
    {
        var coords = _transform.GetMapCoordinates(args.Flash);
        var direction = ent.Comp.Reverse ? args.Angle + Math.PI : args.Angle;

        // CMU14: with particles off, a launcher still puffs its sprite backblast smoke
        if (_particles.ParticlesOff && ent.Comp.ParticlesOffFallback.Count > 0)
        {
            var from = _transform.GetMapCoordinates(ent);
            for (var i = 0; i < ent.Comp.ParticlesOffFallback.Count; i++)
            {
                Spawn(ent.Comp.ParticlesOffFallback[i], new MapCoordinates(from.Position + direction.ToVec() * (i + 1), from.MapId));
            }

            return;
        }
        foreach (var effect in ent.Comp.Effects)
        {
            // Keep any other authored emitters alongside the directed exhaust.
            if (ent.Comp.Reverse && effect.Id == "CMURocketBackblast" &&
                EntityManager.System<CMU14.PlanetSky.CMUCombatParticleSystem>().Backblast(ent.Owner, args.Angle.ToVec()))
                continue;

            _particles.CreateParticle(effect, coords, direction, ent.Comp.ColorOverride);
        }
    }
}
