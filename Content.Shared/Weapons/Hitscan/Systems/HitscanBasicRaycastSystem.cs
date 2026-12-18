using System.Numerics;
using Content.Shared.CMU14.Weapons.Hitscan; // CMU14: opt-in fixture raycasts.
using Content.Shared.Administration.Logs;
using Content.Shared.Damage.Components;
using Content.Shared.Database;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Shared.Weapons.Hitscan.Systems;

public sealed partial class HitscanBasicRaycastSystem : EntitySystem
{
    [Dependency] private CMUFixtureHitscanSystem _cmuHitscan = default!; // CMU14
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ISharedAdminLogManager _log = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    [Dependency] private EntityQuery<HitscanBasicVisualsComponent> _visualsQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<HitscanBasicRaycastComponent, HitscanTraceEvent>(OnHitscanFired);
    }

    private void OnHitscanFired(Entity<HitscanBasicRaycastComponent> ent, ref HitscanTraceEvent args)
    {
        var shooter = args.Shooter ?? args.Gun;
        var mapCords = _transform.ToMapCoordinates(args.FromCoordinates);
        var ray = new CollisionRay(mapCords.Position, args.ShotDirection, (int) ent.Comp.CollisionMask);
        // CMU14 Begin: only opted-in weapons use the fixture geometry policy.
        var rayCastResults = HasComp<CMUFixtureHitscanComponent>(ent)
            ? _cmuHitscan.Cast(mapCords.MapId, ray, ent.Comp.MaxDistance, shooter)
            : _physics.IntersectRay(mapCords.MapId, ray, ent.Comp.MaxDistance, shooter, false);
        rayCastResults = CMULagCompensate(rayCastResults, args, shooter, mapCords, ray, ent.Comp.MaxDistance);
        // CMU14 End

        var target = args.Target;
        // If you are in a container, use the raycast result
        // Otherwise:
        //  1.) Hit the first entity that you targeted.
        //  2.) Hit the first entity that doesn't require you to aim at it specifically to be hit.
        var result = _container.IsEntityOrParentInContainer(shooter)
            ? rayCastResults.FirstOrNull()
            : rayCastResults.FirstOrNull(hit => hit.HitEntity == target
                                                || CompOrNull<RequireProjectileTargetComponent>(hit.HitEntity)?.Active != true);
        result = CMUBarricadeIntercept(result, mapCords, args.ShotDirection, ent.Comp.MaxDistance, shooter, args.Gun); // CMU14: barricades block rays like bullets

        var distanceTried = result?.Distance ?? ent.Comp.MaxDistance;

        // Do visuals without an event. They should always happen and putting it on the attempt event is weird!
        // If more stuff gets added here, it should probably be turned into an event.
        FireEffects(args.FromCoordinates, distanceTried, args.ShotDirection.ToAngle(), ent.Owner, hitEntity: result?.HitEntity, cmuPredictedBy: CMUPredictingShooter(args)); // CMU14: hitEntity, cmuPredictedBy

        // CMU14: log once after the ray resolves.
        // Admin logging
        // if (result?.HitEntity != null)
        // {
        //     _log.Add(LogType.HitScanHit,
        //         $"{ToPrettyString(shooter):user} hit {ToPrettyString(result.Value.HitEntity):target}"
        //         + $" using {ToPrettyString(args.Gun):entity}.");
        // }

        var data = new HitscanRaycastFiredData
        {
            ShotDirection = args.ShotDirection,
            Gun = args.Gun,
            Hitscan = ent.Owner,
            Shooter = args.Shooter,
            HitEntity = result?.HitEntity,
        };

        var attemptEvent = new AttemptHitscanRaycastFiredEvent { Data = data };
        RaiseLocalEvent(ent, ref attemptEvent);

        if (attemptEvent.Cancelled)
            return;

        var hitEvent = new HitscanRaycastFiredEvent { Data = data };
        RaiseLocalEvent(ent, ref hitEvent);

        if (data.HitEntity != null)
        {
            // CMU14: distinguish actual damage from a blocked hit.
            _log.Add(LogType.HitScanHit,
                $"{ToPrettyString(shooter):user} hit {ToPrettyString(data.HitEntity):target} using {ToPrettyString(args.Gun):entity} and dealt {hitEvent.CMUDamage:damage} damage.");

            var strikeEvent = new HitscanRaycastStrikeEvent { Data = data };
            RaiseLocalEvent(data.HitEntity.Value, ref strikeEvent);
        }
    }

    /// <summary>
    /// Create visual effects for the fired hitscan weapon.
    /// </summary>
    /// <param name="fromCoordinates">Location to start the effect.</param>
    /// <param name="distance">Distance of the hitscan shot.</param>
    /// <param name="shotAngle">Angle of the shot.</param>
    /// <param name="hitscanUid">The hitscan entity itself.</param>
    /// <param name="muzzleFlash">CMU14: whether to draw the muzzle flash, off for ricochet legs after the first.</param>
    /// <param name="cmuPredictedBy">CMU14: a shooter whose client already drew this beam itself.</param>
    public void FireEffects(EntityCoordinates fromCoordinates, float distance, Angle shotAngle, EntityUid hitscanUid, bool muzzleFlash = true, EntityUid? hitEntity = null, EntityUid? cmuPredictedBy = null) // CMU14: public, muzzleFlash, hitEntity, cmuPredictedBy
    {
        // CMU14 Begin: build the effects separately so the shooter's client can predict them.
        if (CMUBuildEffects(fromCoordinates, distance, shotAngle, hitscanUid, muzzleFlash, hitEntity) is not { } ev)
            return;

        // The shooter's client already drew this beam; tagging it lets that client keep its own copy
        // or replace it if this one disagrees.
        if (ev.CMUBeam is { } beam && cmuPredictedBy is { } predictedBy)
            ev.CMUBeam = beam with { PredictedBy = GetNetEntity(predictedBy) };

        RaiseNetworkEvent(ev, Filter.Pvs(fromCoordinates, entityMan: EntityManager));
    }

    /// <summary>CMU14: the effects <see cref="FireEffects"/> sends, without sending them.</summary>
    public SharedGunSystem.HitscanEvent? CMUBuildEffects(EntityCoordinates fromCoordinates, float distance, Angle shotAngle, EntityUid hitscanUid, bool muzzleFlash = true, EntityUid? hitEntity = null)
    {
        if (distance == 0 || !_visualsQuery.TryComp(hitscanUid, out var vizComp))
            return null;
        // CMU14 End

        var sprites = new List<(NetCoordinates coordinates, Angle angle, SpriteSpecifier sprite, float scale)>();
        // CMU14: laser beam
        int muzzleIndex = -1, travelIndex = -1, impactIndex = -1;
        var cmuFrom = _transform.ToMapCoordinates(fromCoordinates);
        var cmuAngle = shotAngle;
        // CMU14
        var fromXform = Transform(fromCoordinates.EntityId);

        // We'll get the effects relative to the grid / map of the firer
        // Look you could probably optimise this a bit with redundant transforms at this point.

        var gridUid = fromXform.GridUid;
        if (gridUid != fromCoordinates.EntityId && TryComp(gridUid, out TransformComponent? gridXform))
        {
            var (_, gridRot, gridInvMatrix) = _transform.GetWorldPositionRotationInvMatrix(gridXform);
            var map = _transform.ToMapCoordinates(fromCoordinates);
            fromCoordinates = new EntityCoordinates(gridUid.Value, Vector2.Transform(map.Position, gridInvMatrix));
            shotAngle -= gridRot;
        }
        else
        {
            shotAngle -= _transform.GetWorldRotation(fromXform);
        }

        if (distance >= 1f)
        {
            if (muzzleFlash && vizComp.MuzzleFlash != null) // CMU14: muzzleFlash
            {
                var coords = fromCoordinates.Offset(shotAngle.ToVec().Normalized() / 2);
                var netCoords = GetNetCoordinates(coords);

                muzzleIndex = sprites.Count; // CMU14: laser beam
                sprites.Add((netCoords, shotAngle, vizComp.MuzzleFlash, 1f));
            }

            if (vizComp.TravelFlash != null)
            {
                var coords = fromCoordinates.Offset(shotAngle.ToVec() * (distance + 0.5f) / 2);
                var netCoords = GetNetCoordinates(coords);

                travelIndex = sprites.Count; // CMU14: laser beam
                sprites.Add((netCoords, shotAngle, vizComp.TravelFlash, distance - 1.5f));
            }
        }

        if (vizComp.ImpactFlash != null)
        {
            var coords = fromCoordinates.Offset(shotAngle.ToVec() * distance);
            var netCoords = GetNetCoordinates(coords);

            impactIndex = sprites.Count; // CMU14: laser beam
            sprites.Add((netCoords, shotAngle.FlipPositive(), vizComp.ImpactFlash, 1f));
        }

        // CMU14 Begin: returned for FireEffects to send.
        if (sprites.Count == 0)
            return null;

        return new SharedGunSystem.HitscanEvent
        {
            Sprites = sprites,
            CMUBeam = CMUBuildBeam(hitscanUid, cmuFrom, cmuAngle, distance, muzzleIndex, travelIndex, impactIndex, hitEntity),
        };
        // CMU14 End
    }
}
