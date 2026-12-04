using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Shared._RMC14.Xenonids.Lunge;

public sealed partial class XenoLungeSystem
{
    public const float LandingReach = 1.25f;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    public bool IsCurrentLunge(Entity<XenoActiveLungeComponent> warrior, ThrownItemComponent flight)
    {
        return warrior.Comp.Running && !warrior.Comp.ContactResolved && warrior.Comp.LungeThrow == flight && flight.Running &&
            !flight.Landed && _mobState.IsAlive(warrior) && !HasComp<StunnedComponent>(warrior);
    }

    public void TryFinishSweptLunge(Entity<XenoActiveLungeComponent> warrior, ThrownItemComponent flight, EntityUid target)
    {
        if (!IsCurrentLunge(warrior, flight) || TerminatingOrDeleted(target) ||
            !_xeno.CanAbilityAttackTarget(warrior, target) ||
            !_transform.GetMapCoordinates(warrior).InRange(_transform.GetMapCoordinates(target), LandingReach))
            return;

        if (_net.IsClient)
        {
            // Only the locally controlled Warrior is sampled during prediction. Its velocity
            // can be replayed. The marine's pull, stun and position belong to the server.
            _physics.SetLinearVelocity(warrior, System.Numerics.Vector2.Zero);
            return;
        }

        ApplyLungeHitEffects(warrior.AsNullable(), target, true);
    }

    public bool LungePathClear(MapCoordinates from, MapCoordinates to, EntityUid warrior, EntityUid target)
    {
        return _interaction.InRangeUnobstructed(from, to, range: 0,
            collisionMask: SharedInteractionSystem.InRangeUnobstructedMask | CollisionGroup.BarricadeImpassable,
            predicate: uid => uid == warrior || uid == target);
    }

    private bool TouchingLungeTarget(EntityUid warrior, EntityUid target)
    {
        return _physicsQuery.TryGetComponent(target, out var body) && body.CanCollide && body.Hard &&
            (body.CollisionLayer & (int) CollisionGroup.ThrownItem) != 0 &&
            _physics.TryGetNearest(warrior, target, out _, out _, out var gap) && gap <= PhysicsConstants.LinearSlop;
    }

    private void OnLungeThrowStopped(Entity<XenoActiveLungeComponent> ent, ref StopThrowEvent args)
    {
        if (ent.Comp.ContactResolved)
            return;

        ent.Comp.ContactResolved = true;
        RemCompDeferred<XenoActiveLungeComponent>(ent);
    }
}
