using Content.Shared._RMC14.Animations;
// CMU14
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Xenonids.Construction.Nest;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Spray;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using CultistComponent = Content.Shared.CMU14.Threats.Mobs.Cultist.CultistComponent;

namespace Content.Shared._RMC14.Xenonids.Construction.AcidPillar;

public sealed partial class AcidPillarSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookup = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedRMCAnimationSystem _rmcAnimation = default!;
    [Dependency] private StandingStateSystem _standingState = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private XenoSprayAcidSystem _xenoSprayAcid = default!;

    private readonly HashSet<Entity<MarineComponent>> _marines = new();
    private readonly HashSet<Entity<XenoComponent>> _xenos = new();
    // CMU14: upstream
    // private readonly HashSet<Entity<CultistComponent>> _cultists = new();
    private readonly HashSet<Entity<TileFireComponent>> _fireTiles = new();

    // CMU14: upstream
    // private bool CanTarget(EntityUid pillar, EntityUid target)
    private enum PillarTargetPriority
    {
        Ally,
        Enemy,
        FireTile,
        None,
    }

    private PillarTargetPriority GetTargetPriority(EntityUid pillar, EntityUid target)
    {
        if (_mobState.IsDead(target) || HasComp<XenoNestedComponent>(target))
            // CMU14: upstream
            // return false;
            return PillarTargetPriority.None;

        if (HasComp<CultistComponent>(target))
            // CMU14: upstream
            // return false;
            return PillarTargetPriority.None;

        if (HasComp<TileFireComponent>(target))
            return PillarTargetPriority.FireTile;

        if (_hive.FromSameHiveOrAlly(pillar, target))
        {
            return HasComp<XenoComponent>(target) &&
                   TryComp(target, out FlammableComponent? flammable) &&
                   // CMU14: upstream
                   // flammable.OnFire;
                   flammable.OnFire
                ? PillarTargetPriority.Ally
                : PillarTargetPriority.None;
        }

        if (_mobState.IsIncapacitated(target) ||
            _standingState.IsDown(target) ||
            HasComp<StunnedComponent>(target))
        {
            return PillarTargetPriority.None;
        }

        // CMU14: upstream
        // return !_mobState.IsIncapacitated(target) &&
               // !_standingState.IsDown(target) &&
               // !HasComp<StunnedComponent>(target);
        return PillarTargetPriority.Enemy;
    }

    // CMU14: upstream
    // private void TrySetIfCloserTarget(ref (EntityUid Ent, float Range) closest, EntityUid pillar, EntityUid target, EntityCoordinates coords)
    private void TrySetIfCloserTarget(
        ref (EntityUid Ent, float Distance, PillarTargetPriority Priority) closest,
        EntityUid pillar,
        EntityUid target,
        EntityCoordinates coords,
        float minDistance = 0f)
    {
        // CMU14: upstream
        // if (!CanTarget(pillar, target))
        var priority = GetTargetPriority(pillar, target);
        if (priority == PillarTargetPriority.None)
            return;

        var targetCoords = _transform.GetMoverCoordinates(target);
        if (!coords.TryDistance(EntityManager, targetCoords, out var distance) ||
            // CMU14: upstream
            // distance >= closest.Range)
            distance < minDistance ||
            priority > closest.Priority ||
            (priority == closest.Priority && distance >= closest.Distance))
        {
            return;
        }

        if (!_interaction.InRangeUnobstructed(pillar, targetCoords, distance + 0.1f))
            return;

        // CMU14: upstream
        // closest = (target, distance);
        closest = (target, distance, priority);
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;
        var query = EntityQueryEnumerator<AcidPillarComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (HasComp<ActiveAcidSprayingComponent>(uid))
                comp.NextCheck = time + comp.CheckEvery;

            if (time < comp.NextCheck)
                continue;

            if (time < comp.Next)
                continue;

            comp.Next = time + comp.Cooldown;

            _marines.Clear();
            _xenos.Clear();
            // CMU14: upstream
            // _cultists.Clear();
            _fireTiles.Clear();

            var pillarCoords = _transform.GetMoverCoordinates(uid);
            _entityLookup.GetEntitiesInRange(pillarCoords, comp.Range, _marines, LookupFlags.Uncontained);
            _entityLookup.GetEntitiesInRange(pillarCoords, comp.Range, _xenos, LookupFlags.Uncontained);
            // CMU14: upstream
            // _entityLookup.GetEntitiesInRange(pillarCoords, comp.Range, _cultists, LookupFlags.Uncontained);
            _entityLookup.GetEntitiesInRange(pillarCoords, comp.Range, _fireTiles, LookupFlags.Uncontained);

            // CMU14: upstream
            // (EntityUid Ent, float Range) closest = (default, float.MaxValue);
            (EntityUid Ent, float Distance, PillarTargetPriority Priority) closest = (default, float.MaxValue, PillarTargetPriority.None);
            foreach (var marine in _marines)
            {
                TrySetIfCloserTarget(ref closest, uid, marine, pillarCoords);
            }

            foreach (var xeno in _xenos)
            {
                TrySetIfCloserTarget(ref closest, uid, xeno, pillarCoords);
            }

            // CMU14: upstream
            // foreach (var cultist in _cultists)
            foreach (var fireTile in _fireTiles)
            {
                // CMU14: upstream
                // TrySetIfCloserTarget(ref closest, uid, cultist, pillarCoords);
                // An acid line needs at least one tile of travel to spawn a splatter.
                TrySetIfCloserTarget(ref closest, uid, fireTile, pillarCoords, minDistance: 0.5f);
            }

            if (closest.Ent == default)
                continue;

            var end = _transform.GetMoverCoordinates(closest.Ent);
            _xenoSprayAcid.CreateLine(uid, pillarCoords, end, comp.AcidSpreadDelay, comp.Range, comp.Acid, false);
            _rmcAnimation.TryFlick(uid, comp.FiringSprite, comp.IdleSprite);
        }
    }
}
