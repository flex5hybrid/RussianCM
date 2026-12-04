using Content.Shared.CMU14.Dropship.Cas;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Spawners;
using Content.Shared.Coordinates;
using Content.Shared.Coordinates.Helpers;
using System.Numerics;

namespace Content.Shared._RMC14.Dropship.Weapon;

public abstract partial class SharedDropshipWeaponSystem
{
    private bool CMUCommitPass(EntityUid ship, EntityUid? mark, EntityUid? operatorUid)
    {
        if (_net.IsClient)
            return false;
        var pass = EnsureComp<CMUCasPassComponent>(ship);
        string? reason = null;
        if (pass.ReadyAt > _timing.CurTime)
            reason = "cmu-cas-pass-cooling";
        else if (mark is not { } id || TerminatingOrDeleted(id) || HasComp<CMUCommittedCasMarkComponent>(id) ||
                 HasComp<CMUCasFalloutComponent>(id) || HasComp<CMUAircraftFlareComponent>(id) ||
                 TryComp(id, out DropshipTargetComponent? signal) && !signal.IsTargetableByWeapons)
            reason = "cmu-cas-new-mark";
        if (reason != null)
        {
            if (operatorUid is { } user)
                _popup.PopupCursor(Loc.GetString(reason), user, PopupType.SmallCaution);
            return false;
        }
        pass.ReadyAt = _timing.CurTime + TimeSpan.FromSeconds(30);
        if (mark is { } target)
            EnsureComp<CMUCommittedCasMarkComponent>(target);
        return true;
    }

    private static bool CMUUtilityRound(DropshipAmmoComponent ammo)
        => ammo.AmmoType is "minirocket_flir" or "minirocket_smk";

    private static readonly Vector2i[] ClusterOffsets = [new(-2, 1), new(0, 2), new(2, 1), new(-2, -1), new(0, -2), new(2, -1)];

    private MapId CMULandingLevel(AmmoInFlightComponent flight, EntityCoordinates landing)
    {
        var map = _transform.ToMapCoordinates(landing.SnapToGrid(EntityManager));
        if (flight.BreachRadius > 0)
            return CMUTryResolveBreach(flight, landing, map, out var breach) ? breach.MapId : MapId.Nullspace;
        return CMUTryResolveRoofStrike(flight, landing, map, out var surface) ? surface.MapId : map.MapId;
    }

    private void CMULockImpacts(Entity<AmmoInFlightComponent> ent, ref ComponentStartup args)
    {
        var flight = ent.Comp;
        if (_net.IsClient || !flight.Target.IsValid(EntityManager) || flight.CMUOffsets.Count > 0)
            return;
        for (var remaining = flight.ShotsLeft; remaining > 0; remaining -= Math.Max(1, flight.ShotsPerVolley))
        {
            var rotation = flight.PatternRotation ?? (flight.ImpactsPerVolley > 1 ? _random.NextAngle() : Angle.Zero);
            for (var i = 0; i < flight.ImpactsPerVolley; i++)
            {
                Vector2 offset = Vector2.Zero;
                if (flight.CMUClusterPattern)
                    offset = ClusterOffsets[flight.CMUOffsets.Count % ClusterOffsets.Length];
                else if (flight.ImpactsPerVolley > 1)
                    offset = GetLaserImpactOffset(i, flight.ImpactsPerVolley, flight.BulletSpread, rotation, flight.LaserPattern);
                else if (flight.BulletSpread > 0)
                    offset = _random.NextVector2(-flight.BulletSpread, flight.BulletSpread + 1);
                flight.CMUOffsets.Add(offset);
                flight.CMUSurfaces.Add(CMULandingLevel(flight, flight.Target.Offset(offset)));
            }
        }
    }

    private void CMUMarkFootprint(AmmoInFlightComponent flight)
    {
        var shown = new HashSet<EntityCoordinates> { flight.Target.SnapToGrid(EntityManager) };
        var radius = Math.Max(flight.BreachRadius, Math.Max(flight.Fire?.Range ?? 0,
            Math.Max(flight.Fire?.CardinalRange ?? 0, flight.Fire?.OrdinalRange ?? 0)));
        foreach (var offset in flight.CMUOffsets)
        {
            var center = flight.Target.Offset(offset).SnapToGrid(EntityManager);
            for (var x = -radius; x <= radius; x++)
            for (var y = -radius; y <= radius; y++)
            {
                var site = center.Offset(new Vector2(x, y));
                if (!shown.Add(site))
                    continue;
                var marker = Spawn(DropshipTargetMarker, site);
                var lifetime = (float)flight.MarkerDuration.TotalSeconds;
                EnsureComp<TimedDespawnComponent>(marker).Lifetime = lifetime;
                CMUSpawnColumnMarkers(site, lifetime);
            }
        }
    }
}
