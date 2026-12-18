using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Areas;

public sealed partial class AreaSystem
{
    // Ceiling tiers per Docs/ceiling-tiers.md: cumulative, each the tier an action is blocked from.
    public const int CMUTierBlocksLightSupport = 1;
    public const int CMUTierBlocksDrops = 2;
    public const int CMUTierBlocksCAS = 3;
    public const int CMUTierBlocksOrbitalBombardment = 4;

    private EntityQuery<CMUZLevelMapComponent> _cmuZMapQuery;

    private void CMUInitializeCeiling()
    {
        _cmuZMapQuery = GetEntityQuery<CMUZLevelMapComponent>();
    }

    /// <summary>
    /// The ceiling tier over a position. A deliberately graded area owns it; otherwise the world does:
    /// below the surface is 4, under a sealed sky is 3, open sky is 0.
    /// </summary>
    public int CMUTryGetCeilingTier(EntityCoordinates coordinates, out bool authored)
    {
        authored = false;
        if (TryGetArea(coordinates, out var area, out _) && area.Value.Comp.CeilingGraded)
        {
            authored = true;
            return CeilingTierOf(area.Value.Comp);
        }

        return CMUGeometricCeilingTier(_transform.ToMapCoordinates(coordinates));
    }

    /// <summary>
    /// Whether the area here is graded with a roof (tier 1 or higher), so it is covered even when the
    /// level above is never built over it.
    /// </summary>
    public bool CMUHasAuthoredRoof(EntityCoordinates coordinates)
        => TryGetArea(coordinates, out var area, out _)
           && area.Value.Comp.CeilingGraded
           && CeilingTierOf(area.Value.Comp) > 0;

    public bool CMUIsOpenToSky(EntityCoordinates coordinates)
        => CMUIsOnZNetwork(coordinates, out var map)
            ? Ordnance.IsOpenToSky(map)
            : CMUTryGetCeilingTier(coordinates, out _) == 0;

    public int CMUGeometricCeilingTier(MapCoordinates coordinates)
    {
        if (!_map.TryGetMap(coordinates.MapId, out var mapUid) || mapUid is not { } map)
            return 0;

        if (_cmuZMapQuery.TryComp(map, out var zMap) && zMap.Depth < 0)
            return 4;

        return Ordnance.IsOpenToSky(coordinates) ? 0 : 3;
    }

    /// <summary>
    /// Aerial permission. Runtime roof bubbles (hive cores, pylons) always veto. On a z-network map the
    /// level stack is the only other authority: <see cref="CMUZColumnRule.OpenSky"/> actions need every
    /// level above to be an opening, and <see cref="CMUZColumnRule.Column"/> actions (ordnance that falls
    /// down the column) are allowed and resolve their impact on the first level without an opening.
    /// Single-level maps have no geometry to read, so they keep the authored flags and ceiling tiers.
    /// </summary>
    private bool CMUAreaPermits(
        EntityCoordinates coordinates,
        Func<AreaComponent, bool> authored,
        Predicate<Entity<RoofingEntityComponent>> roofDenied,
        int blockedFromTier,
        CMUZColumnRule zRule,
        out bool roofed)
    {
        roofed = IsRoofed(coordinates, roofDenied);
        if (roofed)
            return false;

        if (CMUIsOnZNetwork(coordinates, out var mapCoordinates))
            return zRule == CMUZColumnRule.Column || Ordnance.IsOpenToSky(mapCoordinates);

        if (TryGetArea(coordinates, out var area, out _) && !authored(area.Value.Comp))
            return false;

        return CMUTryGetCeilingTier(coordinates, out _) < blockedFromTier;
    }

    /// <summary>Whether these coordinates sit on a map that belongs to a z-level network.</summary>
    public bool CMUIsOnZNetwork(EntityCoordinates coordinates, out MapCoordinates mapCoordinates)
    {
        mapCoordinates = MapCoordinates.Nullspace;
        if (!coordinates.IsValid(EntityManager))
            return false;

        mapCoordinates = _transform.ToMapCoordinates(coordinates);
        return _transform.GetMap(coordinates) is { } map &&
               EntityManager.System<CMUSharedZLevelsSystem>().TryGetZNetwork(map, out _);
    }

    // Resolved lazily: the ordnance system depends on this one, so a field would be a cycle.
    private CMUTopDownOrdnanceSystem Ordnance => EntityManager.System<CMUTopDownOrdnanceSystem>();

    /// <summary>
    /// Whether the target itself is open to CAS: lasing, flares and air shots need clear sky. On a
    /// z-network map CAS ordnance aimed at a covered tile is not refused; it strikes the roof instead
    /// (see <see cref="CMUCASRoofVeto"/> and the dropship column gate).
    /// </summary>
    public bool CanCAS(EntityCoordinates coordinates, out bool roofed)
        => CMUAreaPermits(coordinates, a => a.CAS, r => !r.Comp.CanCAS, CMUTierBlocksCAS, CMUZColumnRule.OpenSky, out roofed);

    /// Whether a hive core or pylon protects these coordinates from CAS.
    public bool CMUCASRoofVeto(EntityCoordinates coordinates)
        => IsRoofed(coordinates, r => !r.Comp.CanCAS) || CMUIsCasShelter(coordinates);

    public bool CMUIsCasShelter(EntityCoordinates coordinates)
        => TryGetArea(coordinates, out var area, out _) && HasComp<CMUCasShelterComponent>(area.Value.Owner);

    /// <summary>
    /// Whether CAS can be called on these coordinates: lased, flared or fired at. On a z-network map the spot
    /// needs clear sky or a roof CAS can destroy; an indestructible roof, a hive core or a pylon refuses it.
    /// Single-level maps keep the authored CAS rules.
    /// </summary>
    public bool CMUCanCASTarget(EntityCoordinates coordinates)
    {
        if (CMUIsCasShelter(coordinates))
            return false;
        if (!CMUIsOnZNetwork(coordinates, out var map))
            return CanCAS(coordinates);

        if (CMUCASRoofVeto(coordinates))
            return false;

        // Under a roof the strike lands on the topmost level without an opening: CAS must be able to break it.
        return Ordnance.IsOpenToSky(map) || !Ordnance.IsIndestructible(Ordnance.GetTopSurface(map));
    }

    /// An authored CAS denial holds even where the tier is derived: whoever wrote it meant it.
    /// Ignored on z-network maps, where the level stack decides.
    public bool CMUAuthoredDeniesCAS(EntityCoordinates coordinates)
        => !CMUIsOnZNetwork(coordinates, out _) &&
           TryGetArea(coordinates, out var area, out _) && !area.Value.Comp.CAS;
}

/// <summary>How an aerial action reads the z-level column on a z-network map.</summary>
public enum CMUZColumnRule
{
    /// Every level above must be an opening ("clear sky").
    OpenSky,

    /// Allowed; the action falls down the column and stops on the first level without an opening.
    Column,
}
