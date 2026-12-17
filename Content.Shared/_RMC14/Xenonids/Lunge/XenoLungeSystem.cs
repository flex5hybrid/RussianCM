using System.Linq;
using System.Numerics;
using Content.Shared._RMC14.Damage.ObstacleSlamming;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Weapons.Melee;
using Content.Shared._RMC14.Xenonids.Leap;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Physics; // CMU14
using Content.Shared.Popups; // CMU14
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Network;
using Robust.Shared.Physics; // CMU14
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
// CMU14: using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Xenonids.Lunge;

public sealed partial class XenoLungeSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ThrownItemSystem _thrownItem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private StatusEffectQuerySystem _statusEffects = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private XenoSystem _xeno = default!;
    [Dependency] private RMCPullingSystem _rmcPulling = default!;
    [Dependency] private SharedRMCLagCompensationSystem _rmcLagCompensation = default!;
    [Dependency] private RMCObstacleSlammingSystem _rmcObstacleSlamming = default!;
    [Dependency] private XenoLeapSystem _leap = default!;
    [Dependency] private RMCSizeStunSystem _size = default!;
    [Dependency] private SharedPopupSystem _popup = default!; // CMU14

    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<ThrownItemComponent> _thrownItemQuery;

    public override void Initialize()
    {
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _thrownItemQuery = GetEntityQuery<ThrownItemComponent>();

        // CMU14: SubscribeAllEvent<XenoLungePredictedHitEvent>(OnPredictedHit);
        if (_net.IsServer)
            SubscribeLocalEvent<XenoActiveLungeComponent, StopThrowEvent>(OnLungeThrowStopped);

        SubscribeLocalEvent<XenoLungeComponent, XenoLungeActionEvent>(OnXenoLungeAction);
        SubscribeLocalEvent<XenoLungeComponent, MeleeAttackAttemptEvent>(OnAttackAttempt);

        SubscribeLocalEvent<XenoActiveLungeComponent, ThrowDoHitEvent>(OnXenoLungeHit);
        SubscribeLocalEvent<XenoActiveLungeComponent, LandEvent>(OnXenoLungeLand);

        SubscribeLocalEvent<RMCLungeProtectionComponent, XenoLungeHitAttempt>(OnXenoLungeHitAttempt);

        SubscribeLocalEvent<XenoLungeStunnedComponent, PullStoppedMessage>(OnXenoLungeStunnedPullStopped);
    }

    // CMU14: The server resolves contact during the throw. Client hit reports no longer award grabs.
    // private void OnPredictedHit(XenoLungePredictedHitEvent msg, EntitySessionEventArgs args)
    // {
    //     if (_net.IsClient)
    //         return;
    //
    //     if (args.SenderSession.AttachedEntity is not { } ent)
    //         return;
    //
    //     if (!TryComp(ent, out XenoActiveLungeComponent? lunging))
    //         return;
    //
    //     if (GetEntity(msg.Target) is not { Valid: true } target)
    //         return;
    //
    //     if (!lunging.Running)
    //         return;
    //
    //     // CMU14
    //     // if (lunging.Target != target)
    //     //     return;
    //
    //     if (!_rmcLagCompensation.ValidatePredictedHit(target, ent, args.SenderSession, msg.LastRealTick, msg.Substep)) // CMU14
    //         return;
    //
    //     ApplyLungeHitEffects((ent, lunging), target, true, false);
    // }

    private void OnXenoLungeAction(Entity<XenoLungeComponent> xeno, ref XenoLungeActionEvent args)
    {
        if (args.Entity is not { } target)
            return;

        if (!_xeno.CanAbilityAttackTarget(xeno, target))
            return;

        if (args.Handled)
            return;

        var attempt = new XenoLungeAttemptEvent();
        RaiseLocalEvent(xeno, ref attempt);

        if (attempt.Cancelled)
            return;

        args.Handled = true;

        _rmcPulling.TryStopAllPullsFromAndOn(xeno);

        var origin = _transform.GetMapCoordinates(xeno);
        // CMU14 Begin: lag compensation returns parent-local coordinates; use map space for the path.
        var targetCoords = _transform.ToMapCoordinates(_rmcLagCompensation.GetCoordinates(target, xeno));
        // CMU14: the input tick dates the predicted Warrior. LastRealTick dates the remote target.
        var launchOrigin = origin;
        if (args.LaunchTick is { } tick)
        {
            if (args.AimAtInput is { } input && input.IsValid(EntityManager))
            {
                var aim = _transform.ToMapCoordinates(input);
                if ((_net.IsClient && aim.MapId == origin.MapId) || aim.InRange(targetCoords, _rmcLagCompensation.MarginTiles))
                    targetCoords = aim;
            }

            if (_net.IsServer)
            {
                var sample = new CMUGetLungeOriginEvent(tick, origin);
                RaiseLocalEvent(xeno, ref sample);
                // CMU14: if (sample.Origin.InRange(targetCoords, xeno.Comp.Range))
                if (WithinLungeRange(sample.Origin, targetCoords, xeno.Comp.Range))
                    launchOrigin = sample.Origin;
            }
        }
        // CMU14: var diff = targetCoords.Position - origin.Position;
        var diff = targetCoords.Position - launchOrigin.Position;
        var targetDistance = diff.Length();
        diff = targetDistance > 0.0001f ? diff / targetDistance * xeno.Comp.Range : Vector2.Zero;

        // Lunges must not cross barricade lines; the throw only stops on a
        // direct fixture hit, so check the path up front. Barbed wire keeps its block.
        // A barricade behind the victim does not obstruct reaching that victim.
        // CMU14: check cover from the same position that starts the dash.
        // var ray = new CollisionRay(origin.Position, targetDistance > 0.0001f ? diff.Normalized() : Vector2.UnitX, (int) CollisionGroup.BarricadeImpassable);
        var ray = new CollisionRay(launchOrigin.Position, targetDistance > 0.0001f ? diff.Normalized() : Vector2.UnitX, (int) CollisionGroup.BarricadeImpassable);
        foreach (var result in _physics.IntersectRayWithPredicate(origin.MapId, ray, Math.Min(targetDistance, diff.Length()), e => !Transform(e).Anchored))
        {
            if (TryComp(result.HitEntity, out RMCLeapProtectionComponent? protection) &&
                _leap.AttemptBlockLeap(result.HitEntity, protection.StunDuration, protection.BlockSound, xeno, _transform.GetMoverCoordinates(xeno), protection.FullProtection))
                return;

            _popup.PopupEntity(Loc.GetString("cmu-xeno-dash-blocked"), xeno, xeno);
            return;
        }

        // CMU14 End
        var active = EnsureComp<XenoActiveLungeComponent>(xeno);
        // CMU14: active.Origin = origin;
        active.Origin = launchOrigin;
        active.Charge = diff;
        active.Target = target;
        active.TargetCoordinates = targetCoords; // CMU14
        active.Range = xeno.Comp.Range;
        active.StunTime = xeno.Comp.StunTime;
        CaptureLungeGrace(active); // CMU14: validate the selected hitbox once, before the dash moves.
        // CMU14: Dirty(xeno);
        active.ContactResolved = false;
        Dirty(xeno.Owner, active);

        _rmcObstacleSlamming.MakeImmune(xeno, 0.5f);
        // CMU14: _throwing.TryThrow(xeno, diff, 30, animated: false);
        const float lungeSpeed = 30f; // CMU14
        var launched = _throwing.TryThrow(xeno, diff, lungeSpeed, animated: false); // CMU14
        active.LungeThrow = launched ? CompOrNull<ThrownItemComponent>(xeno) : null;
        // CMU14: TryThrow adds an impulse. A lunge sets its own course even when strafing.
        if (active.LungeThrow != null)
        {
            if (launchOrigin != origin)
                _transform.SetMapCoordinates(xeno, launchOrigin);
            _physics.SetLinearVelocity(xeno, diff.Normalized() * lungeSpeed);
        }
        // CMU14 end

        // CMU14: cached contact edges can still describe last tick after either player moves.
        // if (!_physicsQuery.TryGetComponent(xeno, out var physics))
        //     return;
        // foreach (var ent in _physics.GetContactingEntities(xeno.Owner, physics))
        // {
        //     if (ent != target)
        //         continue;
        //     if (ApplyLungeHitEffects(xeno.Owner, ent, true))
        //         return;
        // }
        if (_net.IsServer && TouchingLungeTarget(xeno, target) && ApplyLungeHitEffects(xeno.Owner, target, true))
            return;

        // CMU14: a zero-length or rejected throw has no landing event to end the lunge.
        if (active.LungeThrow == null)
            RemCompDeferred<XenoActiveLungeComponent>(xeno);
    }

    private void OnAttackAttempt(Entity<XenoLungeComponent> ent, ref MeleeAttackAttemptEvent args)
    {
        var netAttacker = GetNetEntity(ent);
        if (!TryComp(GetEntity(args.Target), out XenoLungeStunnedComponent? stunned) ||
            netAttacker != stunned.Stunner)
        {
            return;
        }

        switch (args.Attack)
        {
            case DisarmAttackEvent disarm:
                args.Attack = new LightAttackEvent(disarm.Target, netAttacker, disarm.Coordinates);
                break;
        }
    }

    private void OnXenoLungeHit(Entity<XenoActiveLungeComponent> xeno, ref ThrowDoHitEvent args)
    {
        // CMU14: the client predicts the dash; only the server resolves an impact or changes pulls.
        if (_net.IsClient || !xeno.Comp.Running || xeno.Comp.ContactResolved ||
            args.Component != xeno.Comp.LungeThrow || !args.Component.Running || args.Component.Landed ||
            args.Component.LandTime is not { } landTime || landTime < (_physics.EffectiveCurTime ?? _timing.CurTime))
            return;

        if (!_mobState.IsAlive(xeno) || HasComp<StunnedComponent>(xeno))
        {
            xeno.Comp.ContactResolved = true; // CMU14
            RemCompDeferred<XenoActiveLungeComponent>(xeno);
            return;
        }

        // CMU14: recheck a mob's actual fixtures before applying an engine contact callback.
        if (_xeno.CanAbilityAttackTarget(xeno, args.Target) && !TouchingLungeTarget(xeno, args.Target))
            return;

        ApplyLungeHitEffects(xeno.AsNullable(), args.Target, true);
    }

    private void OnXenoLungeLand(Entity<XenoActiveLungeComponent> ent, ref LandEvent args)
    {
        // CMU14: LandComponent can synchronously raise LandEvent during an interceptor's hit.
        if (ent.Comp.ContactResolved)
            return;

        // CMU14: if (!_pulling.IsPulling(ent))
        if (ent.Comp.LungeThrow is { Deleted: false } flight && CompOrNull<ThrownItemComponent>(ent) == flight &&
            !_pulling.IsPulling(ent))
            ApplyLungeHitEffects(ent.AsNullable(), ent.Comp.Target, false);

        RemCompDeferred<XenoActiveLungeComponent>(ent);
    }

    // CMU14: private bool ApplyLungeHitEffects(Entity<XenoActiveLungeComponent?> xeno, EntityUid targetId, bool stopThrow, bool predicted = true)
    private bool ApplyLungeHitEffects(Entity<XenoActiveLungeComponent?> xeno, EntityUid targetId, bool stopThrow)
    {
        // CMU14: if (!Resolve(xeno, ref xeno.Comp, false))
        if (_net.IsClient || !Resolve(xeno, ref xeno.Comp, false) || !xeno.Comp.Running || xeno.Comp.ContactResolved ||
            !_mobState.IsAlive(xeno) || HasComp<StunnedComponent>(xeno) || TerminatingOrDeleted(targetId))
            return false;

        if (_mobState.IsDead(targetId))
            return false;

        // CMU14: landing without contact must not grab a target that has already moved away.
        var targetCoordinates = _transform.GetMapCoordinates(targetId);
        // CMU14: if (!stopThrow && !targetCoordinates.InRange(_transform.GetMapCoordinates(xeno), 1.25f))
        if (!stopThrow && !targetCoordinates.InRange(_transform.GetMapCoordinates(xeno), LandingReach))
            return false;

        // CMU14: recheck cover at contact, including the short landing fallback. A physical
        // collision with cover still runs its block/protection handler below.
        if (_xeno.CanAbilityAttackTarget(xeno, targetId) &&
            !LungePathClear(_transform.GetMapCoordinates(xeno), targetCoordinates, xeno, targetId))
            return false;

        // LandComponent, StopThrow and protection events can all re-enter this system.
        xeno.Comp.ContactResolved = true;
        // CMU14: only stop the throw that started this lunge, including on same-tile contact.
        // if (_physicsQuery.TryGetComponent(xeno, out var physics) &&
        //     _thrownItemQuery.TryGetComponent(xeno, out var thrown))
        if (_physicsQuery.TryGetComponent(xeno, out var physics) &&
            _thrownItemQuery.TryGetComponent(xeno, out var thrown) && thrown == xeno.Comp.LungeThrow)
        {
            _thrownItem.LandComponent(xeno, thrown, physics, true);

            if (stopThrow)
                _thrownItem.StopThrow(xeno, thrown);
        }

        var ev = new XenoLungeHitAttempt(xeno);
        RaiseLocalEvent(targetId, ref ev);

        if (ev.Cancelled)
        {
            RemCompDeferred<XenoActiveLungeComponent>(xeno); // CMU14: a protected hit consumes the lunge.
            return true;
        }

        if (!_xeno.CanAbilityAttackTarget(xeno, targetId) ||
            (_size.TryGetSize(targetId, out var size) && size >= RMCSizes.Big) ||
            (TryComp<XenoComponent>(targetId, out var xenoComp) && xenoComp.Tier >= 2)) //Fails if big or tier 2 or more
        {
            RemCompDeferred<XenoActiveLungeComponent>(xeno); // CMU14: an absorbed hit consumes the lunge.
            return true;
        }

        if (_net.IsServer)
        {
            var stunTime = _xeno.TryApplyXenoDebuffMultiplier(targetId, xeno.Comp.StunTime);
            _stun.TryParalyze(targetId, stunTime, true);

            var stunned = EnsureComp<XenoLungeStunnedComponent>(targetId);
            stunned.ExpireAt = _timing.CurTime + stunTime;
            stunned.Stunner = GetNetEntity(xeno);
            Dirty(targetId, stunned);
        }

        if (TryComp(xeno, out MeleeWeaponComponent? melee))
        {
            melee.NextAttack = _timing.CurTime;
            Dirty(xeno, melee);
        }

        // CMU14: The server applies the first contact once and replicates the pull and stun.
        // if (_net.IsClient && predicted)
        // {
        //     var predictedEv = new XenoLungePredictedHitEvent(GetNetEntity(targetId), _rmcLagCompensation.GetLastRealTick(null), _rmcLagCompensation.GetClientSubstep()); // CMU14
        //     RaiseNetworkEvent(predictedEv);
        //     if (_timing.InPrediction && _timing.IsFirstTimePredicted)
        //     {
        //         RaisePredictiveEvent(predictedEv);
        //     }
        // }

        StopLunge(xeno);

        // CMU14 Begin: contact establishes the grab at the victim's current position. Rewinding either
        // entity to the original target position can move an intercepted victim through obstacles.
        // _transform.SetMapCoordinates(targetId, xeno.Comp.TargetCoordinates);
        //
        // // Fixes lunges done when hugging a wall that would otherwise not move you
        // var coordinates = _transform.GetMapCoordinates(xeno);
        // if (xeno.Comp.TargetCoordinates.MapId == coordinates.MapId &&
        //     !xeno.Comp.TargetCoordinates.InRange(coordinates, 1.25f))
        // {
        //     var distance = xeno.Comp.TargetCoordinates.Position - coordinates.Position;
        //     var length = distance.Length();
        //     var newPosition = coordinates.Offset(((float) (length - 1.25) / length) * distance);
        //     _transform.SetMapCoordinates(xeno, newPosition);
        // }
        // CMU14 End

        _pulling.TryStartPull(xeno, targetId);
        RemCompDeferred<XenoActiveLungeComponent>(xeno);
        return true;
    }

    private void OnXenoLungeStunnedPullStopped(Entity<XenoLungeStunnedComponent> ent, ref PullStoppedMessage args)
    {
        if (args.PulledUid != ent.Owner)
            return;

        var clearParalysis = false;
        foreach (var effect in ent.Comp.Effects)
        {
            if (effect.Id is "Stun" or "KnockedDown")
            {
                clearParalysis = true;
                continue;
            }

            _statusEffects.TryRemoveStatusEffect(ent, effect);
        }

        if (clearParalysis)
            _stun.TryClearStunAndKnockdown(ent);

        RemCompDeferred<XenoLungeStunnedComponent>(ent.Owner);
    }

    private void OnXenoLungeHitAttempt(Entity<RMCLungeProtectionComponent> ent, ref XenoLungeHitAttempt args)
    {
        if (args.Cancelled)
            return;

        if (!TryComp(args.Lunging, out XenoActiveLungeComponent? lunging))
            return;

        args.Cancelled = _leap.AttemptBlockLeap(ent.Owner, ent.Comp.StunDuration,ent.Comp.BlockSound, args.Lunging, _transform.ToCoordinates(lunging.Origin), ent.Comp.FullProtection);
    }

    private void StopLunge(EntityUid lunging)
    {
        if (!_physicsQuery.TryGetComponent(lunging, out var physics))
            return;

        _physics.SetLinearVelocity(lunging, Vector2.Zero, body: physics);
        _physics.SetBodyStatus(lunging, physics, BodyStatus.OnGround);
    }

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        var stunnedQuery = EntityQueryEnumerator<XenoLungeStunnedComponent>();
        while (stunnedQuery.MoveNext(out var uid, out var stunned))
        {
            if (time < stunned.ExpireAt)
                continue;

            RemCompDeferred<XenoLungeStunnedComponent>(uid);
        }

        // var activeLungeQuery = EntityQueryEnumerator<XenoActiveLungeComponent>();
        // while (activeLungeQuery.MoveNext(out var uid, out var comp))
        // {
        //     if (!TryComp(uid, out ThrownItemComponent? thrown))
        //     {
        //         RemCompDeferred<XenoActiveLungeComponent>(uid);
        //         continue;
        //     }
        //
        //     if (comp.Origin.MapId != comp.TargetCoordinates.MapId)
        //     {
        //         _thrownItem.StopThrow(uid, thrown);
        //         continue;
        //     }
        //
        //     var coords = _transform.GetMapCoordinates(uid);
        //     var range = (comp.Origin.Position - comp.TargetCoordinates.Position).Length();
        //     if (!comp.Origin.InRange(coords, range))
        //     {
        //         if (!_pulling.IsPulling(uid))
        //             ApplyLungeHitEffects((uid, comp), comp.Target, true);
        //     }
        // }
    }
}

[ByRefEvent]
public record struct XenoLungeHitAttempt(EntityUid Lunging, bool Cancelled = false);
