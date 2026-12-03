using Content.Shared.CMU14.ZLevelBuilding;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.ZLevelBuilding;

/// <summary>
/// Keeps multi-tile structures whole in a collapse (GraphAudit FLOW-06). A <see cref="ZFootprintComponent"/>
/// structure is anchored on one tile only, so the per-tile collapse paths would leave it floating when another tile
/// it covers gives way. While the structure is anchored this system places an invisible
/// <see cref="ZFootprintCellComponent"/> marker (<see cref="CellPrototype"/>) on each covered non-origin tile; the
/// collapse paths call <see cref="AddCollapsingOwners"/> so a collapsing cell brings its owner down with it once.
/// A cell lost with its tile (a pried floor) is placed again when a floor is laid there again.
/// </summary>
public sealed class ZFootprintCollapseSystem : EntitySystem
{
    /// <summary>The invisible, unsaved cell marker (footprint.yml). It carries ZDestroyedOnCollapse.</summary>
    public const string CellPrototype = "CMUZFootprintCell";

    [Dependency] private SharedMapSystem _map = default!;

    private EntityQuery<MapGridComponent> _gridQuery;

    // A tile update only visits owners intersecting its chunk. A refill visits just the restored cell.
    private const int IndexChunkSize = 16;
    private readonly Dictionary<(EntityUid Grid, Vector2i Chunk), HashSet<EntityUid>> _ownersByChunk = new();
    private readonly HashSet<(EntityUid Owner, Vector2i Tile)> _missingCells = new();
    private readonly List<(EntityUid Owner, Vector2i Tile)> _refilling = new();

    public override void Initialize()
    {
        base.Initialize();
        _gridQuery = GetEntityQuery<MapGridComponent>();

        SubscribeLocalEvent<ZFootprintComponent, MapInitEvent>(OnFootprintMapInit);
        SubscribeLocalEvent<ZFootprintComponent, AnchorStateChangedEvent>(OnFootprintAnchorChanged);
        SubscribeLocalEvent<ZFootprintComponent, ComponentShutdown>(OnFootprintShutdown);
        SubscribeLocalEvent<ZFootprintCellComponent, AnchorStateChangedEvent>(OnCellAnchorChanged);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(_ =>
        {
            _ownersByChunk.Clear();
            _missingCells.Clear();
        });
    }

    public override void Update(float frameTime)
    {
        if (_missingCells.Count == 0)
            return;

        _refilling.Clear();
        _refilling.AddRange(_missingCells);
        _missingCells.Clear();

        foreach (var (owner, tile) in _refilling)
        {
            if (TerminatingOrDeleted(owner) || !TryComp<ZFootprintComponent>(owner, out var footprint) ||
                footprint.Grid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var grid) || !Covers(footprint, tile))
                continue;

            PlaceCell((owner, footprint), (gridUid, grid), tile);
        }

        _refilling.Clear();
    }

    private void OnFootprintMapInit(Entity<ZFootprintComponent> ent, ref MapInitEvent args)
    {
        if (Transform(ent).Anchored)
            PlaceCells(ent);
    }

    private void OnFootprintAnchorChanged(Entity<ZFootprintComponent> ent, ref AnchorStateChangedEvent args)
    {
        // Before MapInit the MapInit handler places the cells.
        if (args.Anchored && LifeStage(ent) >= EntityLifeStage.MapInitialized)
            PlaceCells(ent);
        else if (!args.Anchored)
            RemoveCells(ent);
    }

    private void OnFootprintShutdown(Entity<ZFootprintComponent> ent, ref ComponentShutdown args)
        => RemoveCells(ent);

    // A cell that lost its tile (or was moved) no longer marks anything; the owner itself is unaffected.
    private void OnCellAnchorChanged(Entity<ZFootprintCellComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (args.Anchored)
            return;

        if (TryComp<ZFootprintComponent>(ent.Comp.Owner, out var owner))
            owner.Cells.Remove(ent.Owner);

        if (!TerminatingOrDeleted(ent))
            QueueDel(ent);
    }

    // A covered tile that regained a floor gets its cell back, so a later collapse there still takes the owner down.
    private void OnTileChanged(ref TileChangedEvent args)
    {
        if (_ownersByChunk.Count == 0)
            return;

        foreach (var change in args.Changes)
        {
            if (!change.OldTile.IsEmpty || change.NewTile.IsEmpty ||
                !_ownersByChunk.TryGetValue((args.Entity.Owner, Chunk(change.GridIndices)), out var owners))
                continue;

            foreach (var owner in owners)
            {
                if (TryComp<ZFootprintComponent>(owner, out var footprint) && Covers(footprint, change.GridIndices))
                    _missingCells.Add((owner, change.GridIndices));
            }
        }
    }

    /// <summary>
    /// Adds to <paramref name="collapsing"/> the owner of every footprint cell in it, once, so a collapse path that
    /// drops or deletes the entities anchored on a tile also takes down a multi-tile structure that covers the tile.
    /// Only a cell the owner still lists counts: once the owner has fallen its cells are dropped from that list (even
    /// while they wait for deletion this tick), so a second covered tile collapsing in the same tick cannot move it
    /// again. The cells stay in the list; they carry ZDestroyedOnCollapse and vanish with the floor.
    /// </summary>
    public void AddCollapsingOwners(List<EntityUid> collapsing)
    {
        var count = collapsing.Count;
        for (var i = 0; i < count; i++)
        {
            if (!TryComp<ZFootprintCellComponent>(collapsing[i], out var cell) ||
                TerminatingOrDeleted(cell.Owner) ||
                !TryComp<ZFootprintComponent>(cell.Owner, out var footprint) ||
                !footprint.Cells.Contains(collapsing[i]) ||
                collapsing.Contains(cell.Owner))
                continue;

            collapsing.Add(cell.Owner);
        }
    }

    private static bool Covers(ZFootprintComponent footprint, Vector2i tile)
    {
        var offset = tile - footprint.Origin;
        return offset.X >= 0 && offset.Y >= 0 && offset.X < footprint.Size.X && offset.Y < footprint.Size.Y &&
               (offset.X != 0 || offset.Y != 0);
    }

    private void PlaceCells(Entity<ZFootprintComponent> ent)
    {
        RemoveCells(ent);

        var xform = Transform(ent);
        if (!xform.Anchored || xform.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var grid))
            return;

        ent.Comp.Grid = gridUid;
        ent.Comp.Origin = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
        UpdateIndex(ent, gridUid, add: true);
        for (var x = 0; x < ent.Comp.Size.X; x++)
        {
            for (var y = 0; y < ent.Comp.Size.Y; y++)
            {
                if (x == 0 && y == 0)
                    continue;

                var tile = ent.Comp.Origin + new Vector2i(x, y);
                PlaceCell(ent, (gridUid, grid), tile);
            }
        }
    }

    private void PlaceCell(Entity<ZFootprintComponent> ent, Entity<MapGridComponent> grid, Vector2i tile)
    {
        if (!_map.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            HasOwnCell(ent, grid.Owner, grid.Comp, tile))
            return;

        var cellUid = Spawn(CellPrototype, _map.GridTileToLocal(grid.Owner, grid.Comp, tile));
        EnsureComp<ZFootprintCellComponent>(cellUid).Owner = ent.Owner;
        ent.Comp.Cells.Add(cellUid);
    }

    private static Vector2i Chunk(Vector2i tile) => SharedMapSystem.GetChunkIndices(tile, IndexChunkSize);

    private void UpdateIndex(Entity<ZFootprintComponent> ent, EntityUid grid, bool add)
    {
        var first = Chunk(ent.Comp.Origin);
        var last = Chunk(ent.Comp.Origin + ent.Comp.Size - Vector2i.One);
        for (var x = first.X; x <= last.X; x++)
        for (var y = first.Y; y <= last.Y; y++)
        {
            var key = (grid, new Vector2i(x, y));
            if (add)
            {
                if (!_ownersByChunk.TryGetValue(key, out var owners))
                {
                    owners = new HashSet<EntityUid>();
                    _ownersByChunk.Add(key, owners);
                }

                owners.Add(ent.Owner);
            }
            else if (_ownersByChunk.TryGetValue(key, out var owners))
            {
                owners.Remove(ent.Owner);
                if (owners.Count == 0)
                    _ownersByChunk.Remove(key);
            }
        }
    }

    private bool HasOwnCell(Entity<ZFootprintComponent> ent, EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        foreach (var anchored in _map.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (ent.Comp.Cells.Contains(anchored) && !TerminatingOrDeleted(anchored))
                return true;
        }

        return false;
    }

    private void RemoveCells(Entity<ZFootprintComponent> ent)
    {
        foreach (var cell in ent.Comp.Cells)
        {
            if (!TerminatingOrDeleted(cell))
                QueueDel(cell);
        }

        ent.Comp.Cells.Clear();

        if (ent.Comp.Grid is { } grid)
            UpdateIndex(ent, grid, add: false);

        ent.Comp.Grid = null;
    }
}
