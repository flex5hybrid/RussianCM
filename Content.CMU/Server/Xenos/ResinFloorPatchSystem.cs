// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 wray-git
using Content.Shared.CMU14.Xenos;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenos;

/// <summary>
/// Lays and removes the floor tile under a resin patch, so the hive can bridge holes punched by cave-ins and
/// marines can reopen them by cutting the resin back out.
/// </summary>
public sealed partial class ResinFloorPatchSystem : EntitySystem
{
    [Dependency] private  ITileDefinitionManager _tileDef = default!;
    [Dependency] private  SharedMapSystem _map = default!;
    [Dependency] private  SharedTransformSystem _transform = default!;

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
        if (_map.TryGetTileRef(grid.Owner, grid.Comp, indices, out var tileRef) && !tileRef.Tile.IsEmpty)
            return;

        if (_tileDef[patch.Comp.Tile] is not { } def)
            return;

        _map.SetTile(grid.Owner, grid.Comp, indices, new Tile(def.TileId));
        patch.Comp.PlacedTile = true;

        // The tile did not exist when this entity spawned, so its anchor attempt would have been refused.
        // Anchor to the grid we just wrote the tile on, rather than letting the generic lookup pick one
        // when overlapping grids are present.
        var xform = Transform(patch);
        if (!xform.Anchored || xform.ParentUid != grid.Owner)
            _transform.AnchorEntity(patch.Owner, xform, grid.Owner, grid.Comp, indices);
    }

    private void OnTerminating(Entity<ResinFloorPatchComponent> patch, ref EntityTerminatingEvent args)
    {
        if (!patch.Comp.PlacedTile)
            return;

        if (!TryGetTile(patch, out var grid, out var indices))
            return;

        // Reopen the hole. Cutting the resin should cost the hive the crossing, not hand the marines a free
        // permanent floor. The tile write must wait until the patch is fully deleted: setting it now
        // makes the engine detach the dying patch off the tile and log an error.
        Timer.Spawn(TimeSpan.Zero, () =>
        {
            if (TryComp(grid.Owner, out MapGridComponent? gridComp))
                _map.SetTile(grid.Owner, gridComp, indices, Tile.Empty);
        });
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
