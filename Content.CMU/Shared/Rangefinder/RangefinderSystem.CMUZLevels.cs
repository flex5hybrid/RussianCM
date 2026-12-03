using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Content.Shared._RMC14.Rules;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Rangefinder;

/// <summary>
/// Lasing down through openings on a z-network map. Clicking open space aims at the nearest floor below it,
/// and the beam is checked on the user's own level at the point it passes through the opening; every level
/// between the user and the floor must be open there.
/// </summary>
public sealed partial class RangefinderSystem
{
    private CMUSharedZLevelsSystem CMUZLevels => EntityManager.System<CMUSharedZLevelsSystem>();
    private CMUTopDownOrdnanceSystem CMUOrdnance => EntityManager.System<CMUTopDownOrdnanceSystem>();
    private SharedMapSystem CMUMap => EntityManager.System<SharedMapSystem>();

    /// <summary>
    /// The nearest floor below the clicked spot when the spot is an opening, otherwise the spot itself.
    /// </summary>
    public EntityCoordinates CMUResolveLaseTarget(EntityCoordinates clicked)
    {
        var current = _transform.ToMapCoordinates(clicked);
        if (_transform.GetMap(clicked) is not { } map ||
            !CMUZLevels.TryGetZNetwork(map, out _) ||
            !CMUOrdnance.IsOpening(current))
        {
            return clicked;
        }

        Entity<CMUZLevelMapComponent?> level = (map, null);
        while (CMUZLevels.TryMapOffset(level, -1, out var below, out var belowMap))
        {
            var candidate = new MapCoordinates(current.Position, belowMap.MapId);
            if (!CMUOrdnance.IsOpening(candidate))
            {
                return CMUMap.TryFindGridAt(candidate, out var grid, out _)
                    ? _transform.ToCoordinates(grid, candidate)
                    : _transform.ToCoordinates(candidate);
            }

            level = (below.Value.Owner, below.Value.Comp);
        }

        return clicked;
    }

    /// <summary>
    /// The point on the viewer's level the beam to <paramref name="target"/> passes through. On the same level
    /// that is the target itself; below, it is the opening above the target, and every level from the viewer's
    /// down to the target's must be open there.
    /// </summary>
    public bool CMUTryGetSightPoint(EntityUid viewer, MapCoordinates target, out MapCoordinates sight)
    {
        var viewerCoords = _transform.GetMapCoordinates(viewer);
        sight = target;
        if (viewerCoords.MapId == target.MapId)
            return true;

        if (_transform.GetMap(viewer) is not { } viewerMap ||
            !TryComp(viewerMap, out CMUZLevelMapComponent? viewerZ) ||
            !CMUMap.TryGetMap(target.MapId, out var targetMapUid) ||
            !TryComp(targetMapUid, out CMUZLevelMapComponent? targetZ) ||
            !CMUZLevels.IsSameZNetwork(viewerCoords.MapId, target.MapId) ||
            targetZ.Depth >= viewerZ.Depth)
        {
            return false;
        }

        sight = new MapCoordinates(target.Position, viewerCoords.MapId);
        Entity<CMUZLevelMapComponent?> level = (viewerMap, viewerZ);
        var current = sight;
        while (current.MapId != target.MapId)
        {
            if (!CMUOrdnance.IsOpening(current) ||
                !CMUZLevels.TryMapOffset(level, -1, out var below, out var belowMap))
            {
                return false;
            }

            current = new MapCoordinates(target.Position, belowMap.MapId);
            level = (below.Value.Owner, below.Value.Comp);
        }

        return true;
    }

    /// <summary>Line of sight from the viewer to the target, through openings when it is on a level below.</summary>
    private bool CMUInLaseSight(EntityUid viewer, MapCoordinates target, float range, EntityUid ignored)
    {
        return CMUTryGetSightPoint(viewer, target, out var sight) &&
               _examine.InRangeUnOccluded(
                   _transform.GetMapCoordinates(viewer),
                   sight,
                   range,
                   uid => uid == viewer || uid == ignored);
    }

    /// <summary>
    /// Whether the target is on a planet: its grid or map is one, or any level of its z-network is.
    /// </summary>
    public bool CMUIsLaseSurface(EntityCoordinates target)
    {
        if (HasComp<RMCPlanetComponent>(_transform.GetGrid(target)))
            return true;

        if (_transform.GetMap(target) is not { } map)
            return false;

        if (HasComp<RMCPlanetComponent>(map))
            return true;

        if (!CMUZLevels.TryGetZNetwork(map, out var network))
            return false;

        foreach (var (_, member) in CMUZLevels.GetOrderedNetworkMaps(network.Value))
        {
            if (HasComp<RMCPlanetComponent>(member))
                return true;
        }

        return false;
    }

    /// <summary>The target itself when it is on the user's level, otherwise the user.</summary>
    private EntityCoordinates CMUPopupAt(EntityCoordinates target, EntityUid user)
        => _transform.GetMapId(target) == _transform.GetMapId(user) ? target : Transform(user).Coordinates;
}
