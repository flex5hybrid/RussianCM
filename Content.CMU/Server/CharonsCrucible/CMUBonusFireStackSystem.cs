using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.CMU14.CharonsCrucible;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared._RMC14.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.CharonsCrucible;

/// <summary>
/// Heat stacks from A-M36 beams (CM13 /datum/component/bonus_fire_stack): every hit adds stacks,
/// reaching the threshold ignites the target, and the stacks drain once the target stops getting hit.
/// </summary>
public sealed partial class CMUBonusFireStackSystem : EntitySystem
{
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    private EntityQuery<MobStateComponent> _mobStateQuery;

    public override void Initialize()
    {
        _mobStateQuery = GetEntityQuery<MobStateComponent>();

        SubscribeLocalEvent<CMUBonusFireStackOnHitComponent, ProjectileHitEvent>(OnProjectileHit);
        SubscribeLocalEvent<CMUBonusFireStackOnHitComponent, HitscanDamageDealtEvent>(OnHitscanHit);
    }

    private void OnProjectileHit(Entity<CMUBonusFireStackOnHitComponent> ent, ref ProjectileHitEvent args)
    {
        AddStacks(ent, args.Target);
    }

    private void OnHitscanHit(Entity<CMUBonusFireStackOnHitComponent> ent, ref HitscanDamageDealtEvent args)
    {
        AddStacks(ent, args.Target);
    }

    private void AddStacks(Entity<CMUBonusFireStackOnHitComponent> ent, EntityUid target)
    {
        if (!_mobStateQuery.HasComp(target))
            return;

        if (ent.Comp.Chance < 1 && !_random.Prob(ent.Comp.Chance))
            return;

        var stack = EnsureComp<CMUBonusFireStackComponent>(target);
        stack.Stacks += ent.Comp.Stacks;
        stack.IgniteThreshold = ent.Comp.IgniteThreshold;
        stack.Intensity = ent.Comp.Intensity;
        stack.Duration = ent.Comp.Duration;
        stack.DecayPerSecond = ent.Comp.DecayPerSecond;
        stack.DecayDelay = ent.Comp.DecayDelay;
        stack.LastStack = _timing.CurTime;
        Dirty(target, stack);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUBonusFireStackComponent>();
        while (query.MoveNext(out var uid, out var stack))
        {
            if (stack.Stacks >= stack.IgniteThreshold)
            {
                stack.Stacks = 0;
                // a target already burning keeps its own fire; Ignite would clamp its stacks down to this one's
                var burning = TryComp(uid, out FlammableComponent? flammable) && flammable.OnFire;
                if (!burning && _flammable.CanBeIgnited(uid, uid, stack.Intensity))
                    _flammable.Ignite(uid, stack.Intensity, stack.Duration, stack.Duration, false);
            }
            else if (now > stack.LastStack + stack.DecayDelay)
            {
                stack.Stacks -= stack.DecayPerSecond * frameTime;
            }

            if (stack.Stacks <= 0)
                RemCompDeferred<CMUBonusFireStackComponent>(uid);
        }
    }
}
