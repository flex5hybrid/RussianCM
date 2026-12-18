using System.Numerics;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Physics;
using Content.Shared.Throwing;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using PhysicsTransform = Robust.Shared.Physics.Transform;

namespace Content.Shared.CMU14.Xenomorphs.Lunge;

public sealed partial class CMUWarriorLungeSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private XenoLungeSystem _lunge = default!;
    [Dependency] private XenoSystem _xeno = default!;

    private readonly HashSet<EntityUid> _nearLunge = new();
    private readonly List<(Entity<XenoActiveLungeComponent> Warrior, ThrownItemComponent Flight, EntityUid? Target, bool Grace)> _impacts = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<PhysicsUpdateBeforeSolveEvent>(OnLungeBeforeSolve);
        SubscribeLocalEvent<PhysicsUpdateAfterSolveEvent>(OnLungeAfterSolve);
        SubscribeLocalEvent<XenoActiveLungeComponent, ComponentShutdown>(OnLungeEnded);
    }

    private void OnLungeEnded(Entity<XenoActiveLungeComponent> ent, ref ComponentShutdown args)
    {
        RemCompDeferred<CMUWarriorLungeStepComponent>(ent);
    }

    private void OnLungeBeforeSolve(ref PhysicsUpdateBeforeSolveEvent args)
    {
        var query = EntityQueryEnumerator<XenoActiveLungeComponent, ThrownItemComponent>();
        while (query.MoveNext(out var warrior, out var lunge, out var thrown))
        {
            if ((_net.IsClient && warrior != _players.LocalEntity) || !_lunge.IsCurrentLunge((warrior, lunge), thrown))
                continue;

            var step = EnsureComp<CMUWarriorLungeStepComponent>(warrior);
            step.TargetStarts.Clear();
            step.Origin = _transform.GetMapCoordinates(warrior);
            if (step.Origin.MapId != lunge.Origin.MapId)
                continue;

            step.Flight = thrown;
            _lunge.CheckLungeMovement(lunge);
            step.WarriorStart = _physics.GetPhysicsTransform(warrior);
            _nearLunge.Clear();
            // The solver caps each body's translation per substep at max velocity / tick rate.
            // Include enemies moving into reach from outside the original lunge path.
            var maxTranslation = _config.GetCVar(CVars.MaxLinVelocity) / _timing.TickRate;
            _lookup.GetEntitiesInRange(lunge.Origin.MapId, lunge.Origin.Position,
                lunge.Range + maxTranslation + XenoLungeSystem.GraceReach,
                _nearLunge, LookupFlags.Dynamic | LookupFlags.Approximate);
            foreach (var target in _nearLunge)
            {
                if (!CanSweepTarget(warrior, target))
                    continue;

                step.TargetStarts.Add(target, _physics.GetPhysicsTransform(target));
            }
        }
    }

    private void OnLungeAfterSolve(ref PhysicsUpdateAfterSolveEvent args)
    {
        var query = EntityQueryEnumerator<XenoActiveLungeComponent, CMUWarriorLungeStepComponent, ThrownItemComponent>();
        while (query.MoveNext(out var warrior, out var lunge, out var step, out var thrown))
        {
            var sampledFlight = step.Flight;
            step.Flight = null;
            if ((_net.IsClient && warrior != _players.LocalEntity) || thrown != sampledFlight || !_lunge.IsCurrentLunge((warrior, lunge), thrown) ||
                thrown.LandTime is not { } landTime || args.DeltaTime <= 0)
                continue;

            var end = _transform.GetMapCoordinates(warrior);
            var origin = lunge.Origin;
            if (end.MapId != step.Origin.MapId || end.MapId != origin.MapId)
                continue;

            var stepTime = _physics.EffectiveCurTime ?? _timing.CurTime;
            var lastFraction = (float) (landTime - stepTime).TotalSeconds / args.DeltaTime;
            if (lastFraction < 0)
                continue;

            var warriorEnd = _physics.GetPhysicsTransform(warrior);
            _lunge.CheckLungeMovement(lunge);
            EntityUid? first = null;
            var earliest = float.PositiveInfinity;
            foreach (var (target, start) in step.TargetStarts)
            {
                if (!CanSweepTarget(warrior, target))
                    continue;

                var targetEnd = _transform.GetMapCoordinates(target);
                // A substep can include a teleport or a very fast crossing. Only start a pull
                // while the two bodies are still within the existing landing reach.
                if (!targetEnd.InRange(end, XenoLungeSystem.LandingReach))
                    continue;

                var fraction = LungeContactFraction(warrior, step.WarriorStart, warriorEnd,
                    target, start, _physics.GetPhysicsTransform(target));
                if (!float.IsFinite(fraction) || fraction > lastFraction || fraction > earliest ||
                    fraction == earliest && first is { } other && target.CompareTo(other) >= 0)
                    continue;

                var atHit = new MapCoordinates(Vector2.Lerp(step.Origin.Position, end.Position, fraction), end.MapId);
                var victimAtHit = new MapCoordinates(Vector2.Lerp(start.Position, targetEnd.Position, fraction), end.MapId);
                if (!XenoLungeSystem.WithinLungeRange(origin, atHit, lunge.Range) ||
                    !_lunge.LungePathClear(step.Origin, atHit, warrior, target) ||
                    !_lunge.LungePathClear(atHit, victimAtHit, warrior, target) ||
                    !_lunge.LungePathClear(end, targetEnd, warrior, target))
                    continue;

                earliest = fraction;
                first = target;
            }

            // Physical contact wins immediately, even before reaching the launch-time hitbox.
            var grace = first == null && _net.IsServer && step.TargetStarts.ContainsKey(lunge.Target) &&
                CanGrabRecentPose(warrior, lunge, step, warriorEnd, end, lastFraction);
            if (grace)
                first = lunge.Target;

            step.TargetStarts.Clear();
            // Crossing new cover also ends eligibility for a later substep or landing grab.
            if (first != null || !_lunge.LungePathClear(step.Origin, end, warrior, warrior))
                _impacts.Add(((warrior, lunge), thrown, first, grace));
        }

        // Resolving a grab removes its ThrownItemComponent and can interrupt another throw.
        foreach (var (warrior, flight, target, grace) in _impacts)
        {
            if (!_lunge.IsCurrentLunge(warrior, flight))
                continue;

            if (target is { } victim)
                _lunge.TryFinishSweptLunge(warrior, flight, victim, grace);
            else if (_net.IsServer)
                RemCompDeferred<XenoActiveLungeComponent>(warrior);
        }
        _impacts.Clear();
    }

    private bool CanGrabRecentPose(EntityUid warrior, XenoActiveLungeComponent lunge, CMUWarriorLungeStepComponent step,
        PhysicsTransform warriorEnd, MapCoordinates end, float lastFraction)
    {
        var target = lunge.Target;
        if (lunge.Grace is not { } grace || !CanSweepTarget(warrior, target))
            return false;

        var live = _transform.GetMapCoordinates(target);
        if (!end.InRange(live, XenoLungeSystem.GraceReach))
            return false;

        // Test the original dash against the recorded hitbox without moving either entity.
        var pose = grace.Pose;
        var fraction = LungeContactFraction(warrior, step.WarriorStart, warriorEnd, target, pose, pose);
        if (!float.IsFinite(fraction) || fraction > lastFraction)
            return false;

        var atHit = new MapCoordinates(Vector2.Lerp(step.Origin.Position, end.Position, fraction), end.MapId);
        var recorded = new MapCoordinates(pose.Position, end.MapId);
        return XenoLungeSystem.WithinLungeRange(lunge.Origin, atHit, lunge.Range) &&
            _lunge.LungePathClear(step.Origin, end, warrior, target) &&
            _lunge.LungePathClear(atHit, recorded, warrior, target) &&
            _lunge.LungePathClear(recorded, live, warrior, target) &&
            _lunge.LungePathClear(end, live, warrior, target);
    }

    private bool CanSweepTarget(EntityUid warrior, EntityUid target)
    {
        return !TerminatingOrDeleted(target) && TryComp(target, out PhysicsComponent? body) && body.CanCollide && body.Hard &&
            (body.CollisionLayer & (int) CollisionGroup.ThrownItem) != 0 && _xeno.CanAbilityAttackTarget(warrior, target);
    }

    private float LungeContactFraction(EntityUid warrior, PhysicsTransform start, PhysicsTransform end,
        EntityUid target, PhysicsTransform targetStart, PhysicsTransform targetEnd)
    {
        var travel = end.Position - start.Position;
        var targetTravel = targetEnd.Position - targetStart.Position;
        var turn = (float) Angle.ShortestDistance(start.Quaternion2D.Angle, end.Quaternion2D.Angle).Theta;
        var targetTurn = (float) Angle.ShortestDistance(targetStart.Quaternion2D.Angle, targetEnd.Quaternion2D.Angle).Theta;
        var maxTravel = (travel - targetTravel).Length() + AngularTravel(warrior, turn) + AngularTravel(target, targetTurn);

        // Conservative advancement. Even the closest points on two moving fixtures cannot
        // close a gap faster than their relative translation plus both angular sweep bounds.
        // All distance queries use the same fraction for both bodies, including at t = 0.
        var fraction = 0f;
        for (var i = 0; i < 32 && fraction <= 1f; i++)
        {
            var a = new PhysicsTransform(start.Position + fraction * travel, start.Quaternion2D.Angle + turn * fraction);
            var b = new PhysicsTransform(targetStart.Position + fraction * targetTravel, targetStart.Quaternion2D.Angle + targetTurn * fraction);
            if (!_physics.TryGetNearest(warrior, target, out _, out _, out var gap, a, b))
                break;

            if (gap <= PhysicsConstants.LinearSlop)
                return fraction;
            if (maxTravel <= 0f)
                break;

            fraction += gap / maxTravel;
        }

        return float.PositiveInfinity;
    }

    private float AngularTravel(EntityUid body, float turn)
    {
        // GetWorldAABB includes the body origin, so its diagonal bounds every fixture radius.
        return turn == 0f ? 0f : MathF.Abs(turn) * _physics.GetWorldAABB(body).Size.Length();
    }
}
