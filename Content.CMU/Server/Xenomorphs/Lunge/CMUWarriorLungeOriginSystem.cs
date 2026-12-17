using System.Numerics;
using Content.Server.Movement.Components;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Lunge;

public sealed partial class CMUWarriorLungeOriginSystem : EntitySystem
{
    private const float MaxCorrectionDistance = 1f;
    private static readonly TimeSpan MaxInputAge = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan ContactGrace = TimeSpan.FromMilliseconds(300);
    private const float MaxLaunchDrift = 2f;

    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private XenoLungeSystem _lunge = default!;
    [Dependency] private SharedRMCLagCompensationSystem _lagCompensation = default!;

    private readonly HashSet<EntityUid> _obstacles = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<XenoLungeComponent, CMUGetLungeOriginEvent>(OnGetLungeOrigin);
        SubscribeLocalEvent<LagCompensationComponent, CMUGetLungeGraceEvent>(OnGetLungeGrace);
    }

    private void OnGetLungeGrace(Entity<LagCompensationComponent> target, ref CMUGetLungeGraceEvent args)
    {
        var transform = Transform(target);
        var live = _transform.GetMapCoordinates(target);
        if (!live.InRange(args.Aim, MaxLaunchDrift) ||
            (transform.ParentUid != transform.GridUid && transform.ParentUid != transform.MapUid))
            return;

        // A stationary target may have no moves left in the history buffer.
        if (live.InRange(args.Aim, _lagCompensation.MarginTiles))
        {
            args.Pose = _physics.GetPhysicsTransform(target);
            return;
        }

        // Find the closest recent server pose to the validated aim. Discard history across
        // grid changes or sudden jumps so a teleport cannot leave a grabbable target behind.
        var cutoff = _timing.CurTime - ContactGrace;
        var parent = transform.ParentUid;
        var aim = _transform.ToCoordinates(parent, args.Aim).Position;
        var marginSquared = _lagCompensation.MarginTiles * _lagCompensation.MarginTiles;
        var bestSquared = marginSquared;
        const float maxStep = XenoLungeSystem.MaxMovementStep;
        Vector2? previous = null;
        foreach (var (time, position, angle) in target.Comp.Positions)
        {
            if (time < cutoff)
                continue;

            if (position.EntityId != parent ||
                previous is { } last && Vector2.DistanceSquared(last, position.Position) > maxStep * maxStep)
            {
                args.Pose = null;
                bestSquared = marginSquared;
            }

            previous = position.Position;
            if (position.EntityId != parent)
                continue;

            var distance = Vector2.DistanceSquared(position.Position, aim);
            if (distance > bestSquared)
                continue;

            bestSquared = distance;
            args.Pose = new Robust.Shared.Physics.Transform(_transform.ToMapCoordinates(position).Position,
                _transform.GetWorldRotation(parent) + angle);
        }
    }

    private void OnGetLungeOrigin(Entity<XenoLungeComponent> warrior, ref CMUGetLungeOriginEvent args)
    {
        var now = _timing.CurTick;
        if (args.LaunchTick >= now || HasComp<ThrownItemComponent>(warrior) ||
            !TryComp<LagCompensationComponent>(warrior, out var history))
            return;

        // Ordinary inputs already run on their predicted tick. Only correct a short late walk.
        var age = _timing.TickPeriod * (now.Value - args.LaunchTick.Value);
        if (age > MaxInputAge)
            return;

        var transform = Transform(warrior);
        if (transform.Anchored || transform.MapUid is not { } map ||
            (transform.GridUid != transform.ParentUid && map != transform.ParentUid))
            return;

        // Physics moves stamped with the launch tick happened after input dispatch on that tick.
        var startTime = _timing.CurTime - age;
        EntityCoordinates? prior = null;
        foreach (var (time, position, _) in history.Positions)
        {
            if (time < startTime)
            {
                prior = position;
                continue;
            }

            if (prior is not { } start || position.EntityId != start.EntityId ||
                Vector2.DistanceSquared(start.Position, position.Position) > MaxCorrectionDistance * MaxCorrectionDistance)
                return;
        }

        if (prior is not { } previous || previous.EntityId != transform.ParentUid)
            return;

        var candidate = _transform.ToMapCoordinates(previous);
        var current = args.Origin;
        if (candidate == current || !candidate.InRange(current, MaxCorrectionDistance) ||
            !_lunge.LungePathClear(current, candidate, warrior, warrior))
            return;

        // SetMapCoordinates would attach to a different grid at a docking seam or missing tile.
        var destinationParent = _maps.TryFindGridAt(map, candidate.Position, out var grid, out _) ? grid : map;
        if (destinationParent != transform.ParentUid)
            return;

        // Check the width of the Warrior as well as its center. A newly arrived tank, marine
        // or door in the correction path keeps the launch at the current server position.
        var bounds = _physics.GetHardAABB(warrior);
        var swept = bounds.Union(bounds.Translated(candidate.Position - current.Position));
        _obstacles.Clear();
        _lookup.GetEntitiesIntersecting(current.MapId, swept, _obstacles, LookupFlags.Dynamic | LookupFlags.Static);
        foreach (var uid in _obstacles)
        {
            if (uid != warrior.Owner && uid != transform.ParentUid)
                return;
        }

        args.Origin = candidate;
    }
}
