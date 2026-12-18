using Content.Shared.Maps;
using Content.Shared.Tiles;
using Robust.Shared.Map.Components;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>Floor tiles can't be laid over lava, catwalk or not; only scab resin crusts over it.</summary>
public sealed partial class CMUInLavaSystem
{
    private void InitializeFloorTiles()
    {
        SubscribeLocalEvent<MapGridComponent, FloorTileAttemptEvent>(OnFloorTileAttempt);
    }

    private void OnFloorTileAttempt(Entity<MapGridComponent> grid, ref FloorTileAttemptEvent args)
    {
        if (args.Cancelled ||
            !_map.TryGetTileRef(grid, grid.Comp, args.GridIndices, out var tileRef) ||
            !_tileDefs.TryGetDefinition(tileRef.Tile.TypeId, out var def) ||
            def is not ContentTileDefinition { CMULava: not null })
        {
            return;
        }

        args.Cancelled = true;
    }
}
