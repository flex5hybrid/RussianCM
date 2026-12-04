using System.Diagnostics.CodeAnalysis;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Areas;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Shared.CMU14.ZLevels.Ordnance;

public sealed partial class CMUTopDownOrdnanceSystem : EntitySystem
{
    [Dependency] private AreaSystem _area = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private ITileDefinitionManager _tile = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;

    private EntityQuery<CMUZLevelMapComponent> _zMapQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        _zMapQuery = GetEntityQuery<CMUZLevelMapComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
    }

    /// <summary>
    /// Resolves an X/Y target into the top-down surfaces affected by the ordnance.
    /// Surfaces are returned from highest to lowest.
    /// </summary>
    public bool TryResolveImpactColumn(
        MapCoordinates selected,
        CMUTopDownOrdnanceKind kind,
        [NotNullWhen(true)] out CMUTopDownOrdnanceResult? result)
    {
        result = new CMUTopDownOrdnanceResult(selected);

        if (!_map.TryGetMap(selected.MapId, out var mapUid) ||
            mapUid is not { } resolvedMapUid)
        {
            result.BlockReason = CMUTopDownOrdnanceBlockReason.NoMap;
            return false;
        }

        if (!_zLevels.TryGetZNetwork(resolvedMapUid, out var network))
        {
            return TryResolveSingleSurface(selected, kind, result);
        }

        result.UsesZLevels = true;
        var maps = _zLevels.GetOrderedNetworkMaps(network.Value);
        for (var i = maps.Count - 1; i >= 0; i--)
        {
            var (depth, map) = maps[i];
            if (!_zLevels.TryGetMapCoordinates(map, selected.Position, out var coordinates))
                continue;

            if (!TryGetBlockingSurface(coordinates, depth, out var surface))
                continue;

            if (!CanAffect(surface.Coordinates, kind, out var blockReason))
            {
                result.BlockReason = blockReason;
                return false;
            }

            result.Surfaces.Add(surface);
        }

        if (result.Surfaces.Count > 0)
            return true;

        result.BlockReason = CMUTopDownOrdnanceBlockReason.NoSurface;
        return false;
    }

    /// <summary>
    /// Resolves the next allowed blocking surface below a surface that carving ordnance has already opened.
    /// </summary>
    public bool TryResolveNextSurfaceBelow(
        MapCoordinates current,
        CMUTopDownOrdnanceKind kind,
        [NotNullWhen(true)] out CMUTopDownOrdnanceSurface? surface,
        out CMUTopDownOrdnanceBlockReason blockReason)
    {
        return TryResolveSurfaceBelow(current, kind, true, out surface, out blockReason);
    }

    /// <summary>
    /// Resolves the next allowed blocking surface below a surface before deciding whether to carve it open.
    /// </summary>
    public bool TryResolveSurfaceBelow(
        MapCoordinates current,
        CMUTopDownOrdnanceKind kind,
        [NotNullWhen(true)] out CMUTopDownOrdnanceSurface? surface,
        out CMUTopDownOrdnanceBlockReason blockReason)
    {
        return TryResolveSurfaceBelow(current, kind, false, out surface, out blockReason);
    }

    private bool TryResolveSurfaceBelow(
        MapCoordinates current,
        CMUTopDownOrdnanceKind kind,
        bool requireCurrentOpening,
        [NotNullWhen(true)] out CMUTopDownOrdnanceSurface? surface,
        out CMUTopDownOrdnanceBlockReason blockReason)
    {
        surface = null;
        blockReason = CMUTopDownOrdnanceBlockReason.None;

        if (requireCurrentOpening && !IsOpening(current))
            return false;

        if (!_map.TryGetMap(current.MapId, out var mapUid) ||
            mapUid is not { } resolvedMapUid ||
            !_zLevels.TryGetZNetwork(resolvedMapUid, out var network) ||
            !TryGetDepth(network.Value, resolvedMapUid, out var currentDepth))
        {
            return false;
        }

        var maps = _zLevels.GetOrderedNetworkMaps(network.Value);
        for (var i = maps.Count - 1; i >= 0; i--)
        {
            var (depth, map) = maps[i];
            if (depth >= currentDepth || !_zLevels.TryGetMapCoordinates(map, current.Position, out var coordinates))
                continue;

            if (!TryGetBlockingSurface(coordinates, depth, out var found))
                continue;

            if (!CanAffect(found.Coordinates, kind, out blockReason))
                return false;

            surface = found;
            return true;
        }

        blockReason = CMUTopDownOrdnanceBlockReason.NoSurface;
        return false;
    }

    /// <summary>
    /// Checks whether every connected Z-level above these coordinates is open.
    /// Maps outside a Z-level network have no additional surfaces above them.
    /// </summary>
    public bool IsOpenToSky(MapCoordinates coordinates)
    {
        if (!_map.TryGetMap(coordinates.MapId, out var mapUid) ||
            mapUid is not { } resolvedMapUid)
        {
            return false;
        }

        if (!_zLevels.TryGetZNetwork(resolvedMapUid, out var network))
            return true;

        if (!TryGetDepth(network.Value, resolvedMapUid, out var currentDepth))
        {
            return false;
        }

        foreach (var (depth, map) in _zLevels.GetOrderedNetworkMaps(network.Value))
        {
            if (depth <= currentDepth || !_zLevels.TryGetMapCoordinates(map, coordinates.Position, out var above))
                continue;

            if (!IsOpening(above))
                return false;
        }

        return true;
    }

    /// <summary>
    /// The highest level in the column over these X/Y coordinates that is not an opening: what someone
    /// looking straight down from the sky sees. Falls back to the given coordinates off-network or when
    /// the whole column is open.
    /// </summary>
    public MapCoordinates GetTopSurface(MapCoordinates coordinates)
    {
        if (!_map.TryGetMap(coordinates.MapId, out var mapUid) ||
            mapUid is not { } resolvedMapUid ||
            !_zLevels.TryGetZNetwork(resolvedMapUid, out var network))
        {
            return coordinates;
        }

        var maps = _zLevels.GetOrderedNetworkMaps(network.Value);
        for (var i = maps.Count - 1; i >= 0; i--)
        {
            if (_zLevels.TryGetMapCoordinates(maps[i].Map, coordinates.Position, out var level) &&
                !IsOpening(level))
            {
                return level;
            }
        }

        return coordinates;
    }

    /// <summary>
    /// These X/Y coordinates on every level of the network, the given level first. Off-network, just the
    /// given coordinates. Used to give warnings to people on every level of a strike's column.
    /// </summary>
    public List<MapCoordinates> GetColumnLevels(MapCoordinates coordinates)
    {
        var levels = new List<MapCoordinates> { coordinates };
        if (!_map.TryGetMap(coordinates.MapId, out var mapUid) ||
            mapUid is not { } resolvedMapUid ||
            !_zLevels.TryGetZNetwork(resolvedMapUid, out var network))
        {
            return levels;
        }

        foreach (var (_, map) in _zLevels.GetOrderedNetworkMaps(network.Value))
        {
            if (map != resolvedMapUid && _zLevels.TryGetMapCoordinates(map, coordinates.Position, out var level))
                levels.Add(level);
        }

        return levels;
    }

    public bool IsOpening(MapCoordinates coordinates)
    {
        if (!_map.TryFindGridAt(coordinates, out var gridUid, out var grid))
            return true;

        var tile = _map.WorldToTile(gridUid, grid, coordinates.Position);
        if (!_map.TryGetTileRef(gridUid, grid, tile, out var tileRef))
            return true;

        // Roofs, destroyable ones included, are surfaces even where they render see-through.
        if (!CMUZLevelOpeningCache.IsSkyOpeningTile(tileRef.Tile, _tile))
            return false;

        return !HasSolidStructure(coordinates);
    }

    public bool HasSolidStructure(MapCoordinates coordinates)
    {
        if (!_map.TryFindGridAt(coordinates, out var gridUid, out var grid))
            return false;
        var tile = _map.WorldToTile(gridUid, grid, coordinates.Position);
        // Wall caps remain solid even where a roof has opened.
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (_physicsQuery.TryComp(uid, out var body) &&
                body.BodyType == BodyType.Static &&
                body.Hard &&
                (body.CollisionLayer & (int) CollisionGroup.Impassable) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the tile at these coordinates exists and cannot be destroyed. Such a ceiling can be
    /// neither carved nor passed, so the column gate refuses it before a munition is spent.
    /// </summary>
    public bool IsIndestructible(MapCoordinates coordinates)
    {
        if (!_map.TryFindGridAt(coordinates, out var gridUid, out var grid))
            return false;

        var tile = _map.WorldToTile(gridUid, grid, coordinates.Position);
        return _map.TryGetTileRef(gridUid, grid, tile, out var tileRef) &&
               _tile[tileRef.Tile.TypeId] is ContentTileDefinition { Indestructible: true };
    }

    /// <summary>Surface material used to distinguish an exposed roof from the floor below a hole.</summary>
    public bool IsRoofOrLattice(MapCoordinates coordinates)
    {
        if (!_map.TryFindGridAt(coordinates, out var gridUid, out var grid) ||
            !_map.TryGetTileRef(gridUid, grid, _map.WorldToTile(gridUid, grid, coordinates.Position), out var tile))
            return false;
        var def = (ContentTileDefinition)_tile[tile.Tile.TypeId];
        // Center variants contain the open hole. A second breacher can catch a surviving rim,
        // but passes through the center toward the next intact roof.
        return def.ID == "CMUTornRoof" ? tile.Tile.Variant / 3 != 4 : def.CMUBlocksLookUp;
    }

    private bool TryResolveSingleSurface(
        MapCoordinates selected,
        CMUTopDownOrdnanceKind kind,
        CMUTopDownOrdnanceResult result)
    {
        if (!TryGetBlockingSurface(selected, 0, out var surface))
        {
            result.BlockReason = CMUTopDownOrdnanceBlockReason.NoSurface;
            return false;
        }

        if (!CanAffect(surface.Coordinates, kind, out var blockReason))
        {
            result.BlockReason = blockReason;
            return false;
        }

        result.Surfaces.Add(surface);
        return true;
    }

    private bool TryGetBlockingSurface(
        MapCoordinates coordinates,
        int depth,
        out CMUTopDownOrdnanceSurface surface)
    {
        surface = default;
        if (IsOpening(coordinates))
            return false;

        surface = new CMUTopDownOrdnanceSurface(coordinates, depth);
        return true;
    }

    private bool CanAffect(
        MapCoordinates coordinates,
        CMUTopDownOrdnanceKind kind,
        out CMUTopDownOrdnanceBlockReason blockReason)
    {
        if (!_map.TryGetMap(coordinates.MapId, out var mapUid)
            || mapUid is not { } map
            || !TryComp(map, out TransformComponent? mapXform)
            || mapXform.MapID != coordinates.MapId)
        {
            blockReason = CMUTopDownOrdnanceBlockReason.NoMap;
            return false;
        }

        if (!_map.TryFindGridAt(coordinates, out var grid, out _))
        {
            blockReason = CMUTopDownOrdnanceBlockReason.NoSurface;
            return false;
        }

        var entityCoordinates = _transform.ToCoordinates(grid, coordinates);
        switch (kind)
        {
            case CMUTopDownOrdnanceKind.Mortar:
                if (_area.CanMortarFire(entityCoordinates))
                {
                    blockReason = CMUTopDownOrdnanceBlockReason.None;
                    return true;
                }

                blockReason = CMUTopDownOrdnanceBlockReason.AreaBlocked;
                return false;

            case CMUTopDownOrdnanceKind.OrbitalBombardment:
                if (_area.CanOrbitalBombard(entityCoordinates, out var roofed))
                {
                    blockReason = CMUTopDownOrdnanceBlockReason.None;
                    return true;
                }

                blockReason = roofed
                    ? CMUTopDownOrdnanceBlockReason.Roofed
                    : CMUTopDownOrdnanceBlockReason.AreaBlocked;
                return false;

            // ship scuttle (ob): no area permission applies
            case CMUTopDownOrdnanceKind.Scuttle:
                blockReason = CMUTopDownOrdnanceBlockReason.None;
                return true;

            default:
                blockReason = CMUTopDownOrdnanceBlockReason.AreaBlocked;
                return false;
        }
    }

    private bool TryGetDepth(Entity<CMUZLevelsNetworkComponent> network, EntityUid map, out int depth)
    {
        if (!_zMapQuery.TryComp(map, out var zMap))
        {
            depth = default;
            return false;
        }

        depth = zMap.Depth;
        return true;
    }
}

public enum CMUTopDownOrdnanceKind
{
    Mortar,
    OrbitalBombardment,
    Scuttle,
}

public enum CMUTopDownOrdnanceBlockReason
{
    None,
    NoMap,
    NoSurface,
    AreaBlocked,
    Roofed,
}

public sealed class CMUTopDownOrdnanceResult
{
    public CMUTopDownOrdnanceResult(MapCoordinates selected)
    {
        Selected = selected;
    }

    public MapCoordinates Selected { get; }

    public bool UsesZLevels;

    public CMUTopDownOrdnanceBlockReason BlockReason;

    public List<CMUTopDownOrdnanceSurface> Surfaces { get; } = new();

    public CMUTopDownOrdnanceSurface? FirstImpact => Surfaces.Count > 0 ? Surfaces[0] : null;

    public CMUTopDownOrdnanceSurface? TerminalImpact => Surfaces.Count > 0 ? Surfaces[^1] : null;

    public bool Redirected => FirstImpact is { } impact &&
                              (impact.Coordinates.MapId != Selected.MapId ||
                               (impact.Coordinates.Position - Selected.Position).LengthSquared() > 0.001f);
}

public readonly record struct CMUTopDownOrdnanceSurface(MapCoordinates Coordinates, int Depth);
