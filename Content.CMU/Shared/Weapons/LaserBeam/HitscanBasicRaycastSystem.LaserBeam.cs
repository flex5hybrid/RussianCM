using System.Numerics;
using Content.Shared.CMU14.Weapons.Hitscan;
using Content.Shared.CMU14.Weapons.LaserBeam;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Shared.Weapons.Hitscan.Systems;

// CMU14: the extra data a CMULaserBeam shot sends with its effects, and the shooter's predicted copy of them.
public sealed partial class HitscanBasicRaycastSystem
{
    private CMULaserBeamVisuals? CMUBuildBeam(
        EntityUid hitscan,
        MapCoordinates from,
        Angle angle,
        float distance,
        int muzzleIndex,
        int travelIndex,
        int impactIndex,
        EntityUid? hitEntity)
    {
        if (!TryComp(hitscan, out CMULaserBeamComponent? beam))
            return null;

        var hitSolid = hitEntity is { } hit && !HasComp<MobStateComponent>(hit);

        return new CMULaserBeamVisuals(
            beam.Speed,
            beam.Thickness,
            beam.Linger,
            distance,
            muzzleIndex,
            travelIndex,
            impactIndex,
            from.Position,
            angle,
            hitSolid,
            beam.LightColor,
            beam.LightRadius,
            beam.Scorch);
    }

    /// <summary>
    /// Lets the server move lag-compensated targets back to where a player shooter saw them
    /// (<see cref="CMUHitscanLagCompensationEvent"/>). Shots from anything else keep the plain trace.
    /// </summary>
    private IEnumerable<RayCastResults> CMULagCompensate(
        IEnumerable<RayCastResults> results,
        HitscanTraceEvent args,
        EntityUid ignored,
        MapCoordinates from,
        CollisionRay ray,
        float maxDistance)
    {
        if (args.Shooter is not { } shooter || !HasComp<ActorComponent>(shooter))
            return results;

        var list = new List<RayCastResults>(results);
        var ev = new CMUHitscanLagCompensationEvent(shooter, ignored, from.MapId, from.Position, ray.Direction, maxDistance, ray.CollisionMask, list);
        RaiseLocalEvent(ref ev);
        return ev.Results;
    }

    /// <summary>
    /// The player who fired this leg of a laser beam from a gun in their hands. Their client draws the beam
    /// when they shoot (<see cref="CMUPredictBeam"/>), so the server tags its copy for that client to check against.
    /// Ricochet legs have the reflecting entity as their shooter, so they are still sent to everyone.
    /// </summary>
    private EntityUid? CMUPredictingShooter(HitscanTraceEvent args)
    {
        if (args.Shooter is not { } shooter || args.Gun == shooter || !HasComp<ActorComponent>(shooter))
            return null;

        return Transform(args.Gun).ParentUid == shooter ? shooter : null;
    }

    /// <summary>
    /// Traces a laser beam shot locally and builds the effects the server would send for it, so the shooter's
    /// client can draw the beam from where it sees its own mob instead of where the server last had it.
    /// Returns null for shots that aren't laser beams.
    /// </summary>
    public SharedGunSystem.HitscanEvent? CMUPredictBeam(EntityUid hitscan, EntityUid shooter, EntityUid gun, EntityUid? target, EntityCoordinates from, Vector2 direction)
    {
        if (!HasComp<CMULaserBeamComponent>(hitscan) || !TryComp(hitscan, out HitscanBasicRaycastComponent? raycast))
            return null;

        if (direction.LengthSquared() <= 0f)
            return null;

        direction = Vector2.Normalize(direction);
        var mapCoords = _transform.ToMapCoordinates(from);
        if (mapCoords.MapId == MapId.Nullspace)
            return null;

        // The same trace as OnHitscanFired.
        var ray = new CollisionRay(mapCoords.Position, direction, (int) raycast.CollisionMask);
        var results = HasComp<CMUFixtureHitscanComponent>(hitscan)
            ? _cmuHitscan.Cast(mapCoords.MapId, ray, raycast.MaxDistance, shooter)
            : _physics.IntersectRay(mapCoords.MapId, ray, raycast.MaxDistance, shooter, false);

        var result = _container.IsEntityOrParentInContainer(shooter)
            ? results.FirstOrNull()
            : results.FirstOrNull(hit => hit.HitEntity == target
                                         || CompOrNull<RequireProjectileTargetComponent>(hit.HitEntity)?.Active != true);

        result = CMUBarricadeIntercept(result, mapCoords, direction, raycast.MaxDistance, shooter, gun);
        var distance = result?.Distance ?? raycast.MaxDistance;
        return CMUBuildEffects(from, distance, direction.ToAngle(), hitscan, hitEntity: result?.HitEntity);
    }
}
