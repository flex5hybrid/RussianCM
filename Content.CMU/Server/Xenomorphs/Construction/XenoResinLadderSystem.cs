using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.Xenomorphs.Construction;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Ladder;
using Content.Shared._RMC14.Xenonids.Hive;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Xenomorphs.Construction;

/// <summary>
/// Creates the upper down-ladder for a buildable resin ladder and keeps the pair in sync.
/// </summary>
public sealed partial class XenoResinLadderSystem : EntitySystem
{
    private static readonly EntProtoId ScabResinPrototype = "XenoCollapseResin";

    private static readonly Vector2i[] FootingOffsets =
    {
        new(-1, -1),
        new(0, -1),
        new(1, -1),
        new(-1, 0),
        new(0, 0),
        new(1, 0),
        new(-1, 1),
        new(0, 1),
        new(1, 1),
    };

    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private CMUZLevelsSystem _zLevels = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<XenoResinLadderComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<XenoResinLadderComponent, HiveChangedEvent>(OnHiveChanged);
        SubscribeLocalEvent<XenoResinLadderComponent, EntityTerminatingEvent>(OnRemoved);
        SubscribeLocalEvent<XenoResinLadderComponent, ComponentRemove>(OnRemoved);
    }

    private void OnHiveChanged(Entity<XenoResinLadderComponent> ent, ref HiveChangedEvent args)
    {
        if (_net.IsClient)
            return;

        if (ent.Comp.Other is { } other && !TerminatingOrDeleted(other))
            _hive.SetSameHive(ent.Owner, other);

        foreach (var footing in ent.Comp.Footing)
        {
            if (!TerminatingOrDeleted(footing))
                _hive.SetSameHive(ent.Owner, footing);
        }
    }

    private void OnMapInit(Entity<XenoResinLadderComponent> ent, ref MapInitEvent args)
    {
        if (_net.IsClient || !ent.Comp.SpawnPair)
            return;

        var xform = Transform(ent);
        if (xform.MapUid is not { } map)
            return;

        if (!_zLevels.TryProjectToZMap((map, null), 1, _transform.GetWorldPosition(xform),
                out var upperCoordinates, out var upperMap))
        {
            return;
        }

        var gridUid = default(EntityUid);
        MapGridComponent? grid = null;
        if (TryComp<MapGridComponent>(upperMap.Value.Owner, out var mapGrid))
        {
            gridUid = upperMap.Value.Owner;
            grid = mapGrid;
        }
        else if (_map.TryFindGridAt(upperCoordinates, out gridUid, out var foundGrid))
        {
            grid = foundGrid;
        }
        else
        {
            // An empty tile has no broadphase entry to find. Fall back to the level's grid so
            // scab footing can recreate the tile under and around the ladder.
            foreach (var candidate in _map.GetAllGrids(upperCoordinates.MapId))
            {
                gridUid = candidate.Owner;
                grid = candidate.Comp;
                break;
            }
        }

        if (grid == null)
            return;

        var tile = _map.CoordinatesToTile(gridUid, grid, upperCoordinates);
        var anchored = _map.GetAnchoredEntities(gridUid, grid, tile);
        while (anchored.MoveNext(out var existing))
        {
            // Restore the link if both halves were loaded from a saved map.
            if (TryComp(existing, out XenoResinLadderComponent? existingLadder) &&
                !existingLadder.SpawnPair)
            {
                ent.Comp.Other = existing;
                existingLadder.Other = ent.Owner;
                return;
            }

            if (HasComp<CMUZLevelLadderComponent>(existing) ||
                HasComp<LadderComponent>(existing))
            {
                return;
            }
        }

        // The upper landing may sit in open space; give it scab footing so it can be used.
        SpawnFooting(ent, gridUid, grid, tile);

        var upper = Spawn(ent.Comp.UpperPrototype, _map.GridTileToLocal(gridUid, grid, tile));
        if (!Transform(upper).Anchored)
            _transform.AnchorEntity(upper);

        _hive.SetSameHive(ent.Owner, upper);

        ent.Comp.Other = upper;
        if (TryComp(upper, out XenoResinLadderComponent? upperLadder))
            upperLadder.Other = ent.Owner;
    }

    private void OnRemoved<T>(Entity<XenoResinLadderComponent> ent, ref T args)
    {
        foreach (var footing in ent.Comp.Footing)
        {
            if (!TerminatingOrDeleted(footing) &&
                !EntityManager.IsQueuedForDeletion(footing))
            {
                QueueDel(footing);
            }
        }

        ent.Comp.Footing.Clear();

        if (ent.Comp.Other is not { } other ||
            other == ent.Owner ||
            TerminatingOrDeleted(other) ||
            EntityManager.IsQueuedForDeletion(other))
        {
            return;
        }

        QueueDel(other);
    }

    private void SpawnFooting(Entity<XenoResinLadderComponent> ent, EntityUid gridUid, MapGridComponent grid, Vector2i center)
    {
        foreach (var offset in FootingOffsets)
        {
            var tile = center + offset;
            if (!IsEmptyTile(gridUid, grid, tile))
                continue;

            var scab = Spawn(ScabResinPrototype, _map.GridTileToLocal(gridUid, grid, tile));
            ent.Comp.Footing.Add(scab);
            _hive.SetSameHive(ent.Owner, scab);
        }
    }

    private bool IsEmptyTile(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        return !_map.TryGetTileRef(gridUid, grid, tile, out var tileRef) ||
               tileRef.Tile.IsEmpty;
    }
}
