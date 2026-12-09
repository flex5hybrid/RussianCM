// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 wray-git
using Content.Server.CMU14.ZLevelBuilding;
using Content.Shared.CMU14.Xenos;
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Xenos;

/// <summary>
/// Lays and removes the floor tile under a resin patch, so the hive can bridge holes punched by cave-ins and
/// marines can reopen them by cutting the resin back out.
/// </summary>
public sealed partial class ResinFloorPatchSystem : EntitySystem
{
    [Dependency] private TileApplierSystem _floors = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ResinFloorPatchComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ResinFloorPatchComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnMapInit(Entity<ResinFloorPatchComponent> patch, ref MapInitEvent args)
    {
        if (!TryGetTile(patch, out var grid, out var indices))
            return;

        // Only skip when a real tile already exists. A missing tile ref is also a hole: map grids delete
        // chunks once every tile in them is empty, so a bridge over that area has no chunk at all.
        // Built over existing floor this does nothing, and the floor is then left alone when the resin dies.
        if (_map.TryGetTileRef(grid.Owner, grid.Comp, indices, out var tileRef) &&
            !CMUZLevelOpeningCache.IsFallThroughTile(tileRef.Tile, _tileDef))
            return;

        if (_tileDef[patch.Comp.Tile] is not { } def)
            return;

        var coordinates = _map.GridTileToLocal(grid.Owner, grid.Comp, indices);
        if (!new ZBuildAllowed().Condition(patch.Owner, coordinates, Direction.South) ||
            !new ZFloorWouldBeSupported().Condition(patch.Owner, coordinates, Direction.South))
        {
            QueueDel(patch);
            return;
        }

        patch.Comp.SupportMarker = _floors.LayFloor(grid, indices, Transform(patch).MapUid, new Tile(def.TileId));

        // The tile did not exist when this entity spawned, so its anchor attempt would have been refused.
        // Anchor to the grid we just wrote the tile on, rather than letting the generic lookup pick one
        // when overlapping grids are present.
        var xform = Transform(patch);
        if (!xform.Anchored || xform.ParentUid != grid.Owner)
            _transform.AnchorEntity(patch.Owner, xform, grid.Owner, grid.Comp, indices);
    }

    private void OnTerminating(Entity<ResinFloorPatchComponent> patch, ref EntityTerminatingEvent args)
    {
        if (patch.Comp.SupportMarker is not { } marker || TerminatingOrDeleted(marker))
            return;

        _floors.QueueFloorRemoval(marker);
        QueueDel(marker);
    }

    private bool TryGetTile(EntityUid uid, out Entity<MapGridComponent> grid, out Vector2i indices)
    {
        grid = default;
        indices = default;

        var xform = Transform(uid);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComp))
            return false;

        grid = (gridUid, gridComp);
        indices = _map.TileIndicesFor(gridUid, gridComp, xform.Coordinates);
        return true;
    }
}
