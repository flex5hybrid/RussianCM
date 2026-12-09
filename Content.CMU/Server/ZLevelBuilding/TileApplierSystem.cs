// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 wray-git
// SPDX-License-Identifier: AGPL-3.0-only
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.ZLevelBuilding;

/// <summary>
/// Building overhaul (z-level): turns a constructed <see cref="TileApplierComponent"/> entity into an actual grid
/// tile, then deletes the entity. This is how the construction menu's Tiles section "builds" floor tiles.
///
/// To give tiles structural integrity (tiles cannot carry components themselves), each tile laid on an UPPER
/// z-level also gets an invisible <see cref="TileFloorSupportComponent"/> marker so it participates in the
/// support graph; when that marker is collapsed for lacking support, it removes the floor tile under it.
/// </summary>
public sealed partial class TileApplierSystem : EntitySystem
{
    [Dependency] private  MapSystem _map = default!;
    [Dependency] private  ITileDefinitionManager _tileDef = default!;

    /// <summary>The invisible per-tile support marker spawned on laid floors (see tiles.yml).</summary>
    private const string LaidFloorProto = "CMUZLaidFloor";
    private const string TileFloorSupportProto = "AU14TileFloorSupport";

    private EntityQuery<MapGridComponent> _gridQuery;
    private EntityQuery<CMUZLevelMapComponent> _zMapQuery;
    private readonly Queue<(EntityUid Grid, Vector2i Tile, EntityUid Owner)> _pendingTileRemovals = new();
    private readonly Dictionary<(EntityUid Grid, Vector2i Tile), EntityUid> _queuedTileRemovals = new();

    public override void Initialize()
    {
        base.Initialize();
        _gridQuery = GetEntityQuery<MapGridComponent>();
        _zMapQuery = GetEntityQuery<CMUZLevelMapComponent>();
        SubscribeLocalEvent<TileApplierComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<TileFloorSupportComponent, EntityTerminatingEvent>(OnSupportTerminating);
        SubscribeLocalEvent<ZLaidFloorComponent, AnchorStateChangedEvent>(OnLaidFloorAnchorChanged);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(_ =>
        {
            _pendingTileRemovals.Clear();
            _queuedTileRemovals.Clear();
        });
    }

    private void OnTileChanged(ref TileChangedEvent args)
    {
        foreach (var change in args.Changes)
            _queuedTileRemovals.Remove((args.Entity, change.GridIndices));
    }

    private void OnMapInit(Entity<TileApplierComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);

        if (xform.GridUid is { } gridUid &&
            _gridQuery.TryComp(gridUid, out var grid) &&
            _tileDef.TryGetDefinition(ent.Comp.Tile, out var def))
        {
            var tile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
            LayFloor((gridUid, grid), tile, xform.MapUid, new Tile(def.TileId));
        }

        // The tile is laid; the applier entity has done its job.
        QueueDel(ent.Owner);
    }

    public EntityUid? LayFloor(Entity<MapGridComponent> grid, Vector2i tile, EntityUid? map, Tile floor)
    {
        var replacing = _queuedTileRemovals.Remove((grid.Owner, tile));
        var newFloor = replacing || !_map.TryGetTileRef(grid.Owner, grid.Comp, tile, out var previous) ||
                       CMUZLevelOpeningCache.IsFallThroughTile(previous.Tile, _tileDef);
        _map.SetTile(grid.Owner, grid.Comp, tile, floor);
        return newFloor ? MarkLaidFloor(grid, tile, map) : null;
    }

    public EntityUid MarkLaidFloor(Entity<MapGridComponent> grid, Vector2i tile, EntityUid? map)
    {
        foreach (var uid in _map.GetAnchoredEntities(grid.Owner, grid.Comp, tile))
        {
            if (!TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
                (HasComp<TileFloorSupportComponent>(uid) || HasComp<ZLaidFloorComponent>(uid)))
                return uid;
        }

        return Spawn(IsUpperLevel(map) ? TileFloorSupportProto : LaidFloorProto, _map.GridTileToLocal(grid.Owner, grid.Comp, tile));
    }

    private void OnLaidFloorAnchorChanged(Entity<ZLaidFloorComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored && !TerminatingOrDeleted(ent))
            QueueDel(ent);
    }

    /// <summary>When a tile's support marker dies (collapses), remove the floor tile it stood for.</summary>
    private void OnSupportTerminating(Entity<TileFloorSupportComponent> ent, ref EntityTerminatingEvent args)
    {
        QueueFloorRemoval(ent.Owner);
    }

    public void QueueFloorRemoval(EntityUid owner)
    {
        var xform = Transform(owner);
        if (!xform.Anchored || xform.GridUid is not { } gridUid || TerminatingOrDeleted(gridUid) || !_gridQuery.TryComp(gridUid, out var grid))
            return;

        var tile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
        _queuedTileRemovals[(gridUid, tile)] = owner;
        _pendingTileRemovals.Enqueue((gridUid, tile, owner));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Process only work that existed at the start of this update. SetTile can terminate other support
        // markers, and those callbacks must also escape their current lifecycle traversal before mutating tiles.
        var count = _pendingTileRemovals.Count;
        for (var i = 0; i < count; i++)
        {
            var pending = _pendingTileRemovals.Dequeue();
            var cell = (pending.Grid, pending.Tile);
            if (!_queuedTileRemovals.TryGetValue(cell, out var owner) || owner != pending.Owner)
                continue;

            _queuedTileRemovals.Remove(cell);

            if (TerminatingOrDeleted(pending.Grid) || !_gridQuery.TryComp(pending.Grid, out var grid))
                continue;

            if (TileHasFloorSupport(pending.Grid, grid, pending.Tile))
                continue;

            _map.SetTile(pending.Grid, grid, pending.Tile, Tile.Empty);
        }
    }

    /// <summary>True if the map is an upper z-level (depth above the ground). Ground/underground/no-z = false.</summary>
    private bool IsUpperLevel(EntityUid? mapUid)
    {
        return mapUid != null && _zMapQuery.TryComp(mapUid.Value, out var z) && z.Depth > 0;
    }

    private bool TileHasFloorSupport(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        foreach (var anchored in _map.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (!TerminatingOrDeleted(anchored) && !EntityManager.IsQueuedForDeletion(anchored) &&
                (HasComp<TileFloorSupportComponent>(anchored) || HasComp<ZLaidFloorComponent>(anchored)))
                return true;
        }

        return false;
    }
}
