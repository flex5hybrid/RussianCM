using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Dropship.Weapon;

public abstract partial class SharedDropshipWeaponSystem
{
    /// <summary>
    /// Column gate. An authored tier is absolute: declared roofs are not carved. A geometric tier 3 is
    /// opened one fire sequence at a time by a breaching munition, and tier 4 rock is reached only by
    /// munitions that say so, as deep as their rating.
    /// </summary>
    private bool CMUCanFireAtColumn(EntityCoordinates coordinates, int zLevelPenetration, int breachRadius, bool penetratesRock)
    {
        if (_area.CMUIsCasShelter(coordinates) ||
            breachRadius > 0 && !CMUTryFindBreachableRoof(coordinates, _transform.ToMapCoordinates(coordinates), out _))
            return false;

        // On a z-network map a roof CAS can destroy does not refuse: the strike lands on the topmost level
        // without an opening (CMUTryResolveRoofStrike). Indestructible roofs, hive cores and pylons refuse.
        if (_area.CMUIsOnZNetwork(coordinates, out _))
            return CasDebug || _area.CMUCanCASTarget(coordinates);

        if (CasDebug || _area.CanCAS(coordinates, out var roofed))
            return true;

        if (roofed)
            return false;

        var tier = _area.CMUTryGetCeilingTier(coordinates, out var authored);
        var target = _transform.ToMapCoordinates(coordinates);

        if (tier >= AreaSystem.CMUTierBlocksOrbitalBombardment)
            return penetratesRock && CMUCountSealedLevelsAbove(target) <= zLevelPenetration;

        if (authored || _area.CMUAuthoredDeniesCAS(coordinates))
            return false;

        if (!CMUTryFindFirstSealedLevel(target, out var level, out var sealedLevel))
            return true;

        // An indestructible ceiling can be neither carved nor passed. Refusing here saves the munition.
        if (_topDownOrdnance.IsIndestructible(sealedLevel))
            return false;

        return level <= zLevelPenetration && breachRadius > 0;
    }

    /// <summary>
    /// The first ceiling above the target that is not an opening, counted from 1 at the level directly above.
    /// </summary>
    private bool CMUTryFindFirstSealedLevel(MapCoordinates target, out int level, out MapCoordinates sealedLevel)
    {
        level = 0;
        sealedLevel = default;
        if (!_map.TryGetMap(target.MapId, out var mapUid) || mapUid is not { } map)
            return false;

        for (var offset = 1; _zLevels.TryMapOffset((map, null), offset, out _, out var above); offset++)
        {
            var candidate = new MapCoordinates(target.Position, above.MapId);
            if (_topDownOrdnance.IsOpening(candidate))
                continue;

            level = offset;
            sealedLevel = candidate;
            return true;
        }

        return false;
    }

    private int CMUCountSealedLevelsAbove(MapCoordinates target)
    {
        if (!_map.TryGetMap(target.MapId, out var mapUid) || mapUid is not { } map)
            return 0;

        var count = 0;
        for (var offset = 1; _zLevels.TryMapOffset((map, null), offset, out _, out var above); offset++)
        {
            if (!_topDownOrdnance.IsOpening(new MapCoordinates(target.Position, above.MapId)))
                count++;
        }

        return count;
    }

    /// <summary>
    /// The topmost level above the target that is not an opening, counted from 1 at the level directly above.
    /// Ordnance falls from the top, so this is the ceiling it meets first.
    /// </summary>
    private bool CMUTryFindTopSealedLevel(MapCoordinates target, out int level, out MapCoordinates sealedLevel)
    {
        level = 0;
        sealedLevel = default;
        if (!_map.TryGetMap(target.MapId, out var mapUid) || mapUid is not { } map)
            return false;

        for (var offset = 1; _zLevels.TryMapOffset((map, null), offset, out _, out var above); offset++)
        {
            var candidate = new MapCoordinates(target.Position, above.MapId);
            if (_topDownOrdnance.IsOpening(candidate))
                continue;

            level = offset;
            sealedLevel = candidate;
        }

        return level > 0;
    }

    private bool CMUIsUnderground(MapCoordinates target)
    {
        return _map.TryGetMap(target.MapId, out var mapUid) &&
               mapUid is { } map &&
               TryComp(map, out CMUZLevelMapComponent? zMap) &&
               zMap.Depth < 0;
    }

    /// <summary>
    /// Breach-first: a breaching munition takes the payload on the first ceiling it meets and opens it, if
    /// that ceiling is within its reach. Nothing falls through on that sequence. Rock (anything over an
    /// underground target) and indestructible tiles never open.
    /// </summary>
    private bool CMUTryResolveBreach(AmmoInFlightComponent flight, EntityCoordinates landing, MapCoordinates target, out MapCoordinates breachAt)
    {
        breachAt = default;
        if (flight.BreachRadius <= 0)
            return false;

        return CMUTryFindBreachableRoof(landing, target, out breachAt);
    }

    private bool CMUTryFindBreachableRoof(EntityCoordinates landing, MapCoordinates target, out MapCoordinates breachAt)
    {
        breachAt = default;
        if (!_area.CMUIsOnZNetwork(landing, out _) || CMUIsUnderground(target) ||
            !_map.TryGetMap(target.MapId, out var mapUid) || mapUid is not { } map)
            return false;
        var found = _topDownOrdnance.IsRoofOrLattice(target);
        breachAt = target;
        for (var offset = 1; _zLevels.TryMapOffset((map, null), offset, out _, out var above); offset++)
        {
            var surface = new MapCoordinates(target.Position, above.MapId);
            if (_topDownOrdnance.IsOpening(surface) && !_topDownOrdnance.IsRoofOrLattice(surface))
                continue;
            found = true;
            breachAt = surface;
        }
        return found && !_topDownOrdnance.IsIndestructible(breachAt) && !_topDownOrdnance.HasSolidStructure(breachAt) &&
               !_area.CMUCASRoofVeto(_transform.ToCoordinates(breachAt));
    }

    /// <summary>Rock-penetrating munitions pass every sealed level within their rating and hit the target.</summary>
    private bool CMUCanPassColumn(MapCoordinates target, int zLevelPenetration, bool penetratesRock)
        => penetratesRock && CMUCountSealedLevelsAbove(target) <= zLevelPenetration;

    /// <summary>
    /// On a z-network map each projectile resolves its own column at its own landing tile: it falls from the
    /// top and detonates on the first level without an opening. That can be a roof above the target's level,
    /// the target's level, or a floor below it when the target's level is open at that tile. A rock-penetrator
    /// passes the sealed levels above the target within its rating. Returns false when it lands at the target.
    /// </summary>
    public bool CMUTryResolveRoofStrike(AmmoInFlightComponent flight, EntityCoordinates landing, MapCoordinates target, out MapCoordinates strikeAt)
    {
        strikeAt = target;
        if (!_area.CMUIsOnZNetwork(landing, out _))
            return false;

        if (!CMUCanPassColumn(target, flight.ZLevelPenetration, flight.PenetratesRock) &&
            CMUTryFindTopSealedLevel(target, out _, out strikeAt))
        {
            return true;
        }

        strikeAt = target;
        return CMUTryFindFloorBelow(target, out strikeAt);
    }

    /// <summary>
    /// When the target's level is open at this tile, the first level below it that is not an opening.
    /// </summary>
    private bool CMUTryFindFloorBelow(MapCoordinates target, out MapCoordinates floor)
    {
        floor = target;
        if (!_topDownOrdnance.IsOpening(target) ||
            !_map.TryGetMap(target.MapId, out var mapUid) || mapUid is not { } map)
        {
            return false;
        }

        for (var offset = -1; _zLevels.TryMapOffset((map, null), offset, out _, out var below); offset--)
        {
            var candidate = new MapCoordinates(target.Position, below.MapId);
            if (_topDownOrdnance.IsOpening(candidate))
                continue;

            floor = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether a munition would reach the target, or breach the roof over it, rather than only strike a
    /// roof it cannot open. Used to pick targets.
    /// </summary>
    private bool CMUCanReachTarget(EntityCoordinates coordinates, int zLevelPenetration, int breachRadius, bool penetratesRock)
    {
        if (!_area.CMUIsOnZNetwork(coordinates, out var target))
            return true;

        if (_area.CMUCASRoofVeto(coordinates))
            return false;

        if (_topDownOrdnance.IsOpenToSky(target) || CMUCanPassColumn(target, zLevelPenetration, penetratesRock))
            return true;

        return breachRadius > 0 &&
               !CMUIsUnderground(target) &&
               CMUTryFindTopSealedLevel(target, out var level, out var roof) &&
               level <= zLevelPenetration &&
               !_topDownOrdnance.IsIndestructible(roof);
    }

    /// <summary>
    /// The strongest reach among the munitions a fire mission will actually fire, so the start gate
    /// asks the same question the mission's shots will. Any munition that can strike lets the mission
    /// start; impacts that cannot are skipped per shot.
    /// </summary>
    private void CMUMissionReach(Entity<DropshipComponent> dropship, FireMissionData missionData, out int penetration, out int breachRadius, out bool penetratesRock)
    {
        penetration = 0;
        breachRadius = 0;
        penetratesRock = false;

        foreach (var weaponOffset in missionData.WeaponOffsets)
        {
            if (weaponOffset.Offset == null)
                continue;

            var weapon = GetEntity(weaponOffset.WeaponId);
            if (!TryGetWeaponLocation(weapon, out _) ||
                !_dropship.TryGetGridDropship(weapon, out var owner) ||
                owner != dropship ||
                !TryGetWeaponAmmo(weapon, out var ammo))
            {
                continue;
            }

            penetration = Math.Max(penetration, ammo.Comp.ZLevelPenetration);
            breachRadius = Math.Max(breachRadius, ammo.Comp.BreachRadius);
            penetratesRock |= ammo.Comp.PenetratesRock;
        }
    }
}
