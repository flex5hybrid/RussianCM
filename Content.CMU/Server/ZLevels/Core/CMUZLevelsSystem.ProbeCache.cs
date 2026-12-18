using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    // Nearby viewers share candidate geometry only. Distances, edge direction, the ray budget
    // and doors/occluders are evaluated for each viewer at the original refresh cadence.
    private const int ProbeCellSize = 4;
    private const int MaxCachedPortals = 96;
    private const int MaxProbeCells = 512;
    private readonly Dictionary<(EntityUid Grid, Vector2i Cell), ProbeCell> _probeCells = new();
    private readonly Dictionary<(EntityUid Grid, Vector2i Tile), ProbeWindow> _probeWindows = new();

    private readonly record struct GridStamp(GameTick Modified, uint Revision, float Size);
    private readonly record struct ProbeWindow(GridStamp Stamp, bool Open);

    private sealed class ProbeCell
    {
        public GridStamp Stamp;
        public Matrix3x2 Matrix;
        public readonly List<CMUZOpeningPortal> Portals = new();
    }

    private GridStamp GetProbeStamp(Entity<MapGridComponent> grid)
        => new(grid.Comp.LastTileModifiedTick, _zOpeningCache.GridRevision(grid.Owner), grid.Comp.TileSize);

    private bool CachedProbeWindow(Entity<MapGridComponent> grid, Vector2i center)
    {
        var key = (grid.Owner, center);
        var stamp = GetProbeStamp(grid);
        if (_probeWindows.TryGetValue(key, out var window) && window.Stamp == stamp)
            return window.Open;

        var extent = new Vector2i(ZProbeOpeningTileRadius, ZProbeOpeningTileRadius);
        var open = _zOpeningCache.HasOpeningInTileBounds(grid, center - extent, center + extent, _map, TilDefMan);
        if (_probeWindows.Count >= MaxProbeCells * 4)
            _probeWindows.Clear();
        _probeWindows[key] = new ProbeWindow(stamp, open);
        return open;
    }

    private void FindProbeOpenings(Entity<MapGridComponent> grid, MapId mapId, Vector2 position)
    {
        var radius = ZProbeOpeningTileRadius * grid.Comp.TileSize;
        if (TryFindCachedProbeOpenings(grid, mapId, position, radius))
            return;

        _zOpeningCache.FindOpeningCentersNear(mapId, position, radius, _probeOpeningCandidates,
            _probeOpeningGrids, _map, _transform, TilDefMan, maxOpenings: MaxProbeOpeningLosChecks + 1);
    }

    private bool TryFindCachedProbeOpenings(Entity<MapGridComponent> grid, MapId mapId, Vector2 position, float radius)
    {
        var cell = new Vector2i((int) MathF.Floor(position.X / ProbeCellSize), (int) MathF.Floor(position.Y / ProbeCellSize));
        var center = (Vector2) cell * ProbeCellSize + new Vector2(ProbeCellSize / 2f);
        // Cover the farthest corner of this cell. Multiple intersecting grids require the
        // general search because they may move independently, even within one game tick.
        var range = radius + ProbeCellSize * 0.71f;
        _probeOpeningGrids.Clear();
        _map.FindGridsIntersecting(mapId, Box2.CenteredAround(center, new Vector2(range * 2)),
            ref _probeOpeningGrids, approx: true, includeMap: true);
        if (_probeOpeningGrids.Count != 1 || _probeOpeningGrids[0].Owner != grid.Owner)
            return false;

        var key = (grid.Owner, cell);
        var stamp = GetProbeStamp(grid);
        var matrix = _transform.GetWorldMatrix(grid.Owner);
        if (!_probeCells.TryGetValue(key, out var entry))
        {
            if (_probeCells.Count >= MaxProbeCells)
                _probeCells.Clear();
            entry = new ProbeCell();
            _probeCells.Add(key, entry);
        }

        if (entry.Stamp != stamp || entry.Matrix != matrix)
        {
            entry.Portals.Clear();
            _zOpeningCache.FindOpeningPortalsNear(mapId, center, range, entry.Portals,
                _probeOpeningGrids, _map, _transform, TilDefMan, edgeOnly: false, maxOpenings: MaxCachedPortals + 1);
            entry.Stamp = stamp;
            entry.Matrix = matrix;
        }

        if (entry.Portals.Count > MaxCachedPortals || !Matrix3x2.Invert(matrix, out var inverse))
            return false;

        // Caller already handled a viewer standing inside an opening.
        var local = Vector2.Transform(position, inverse) / grid.Comp.TileSize;
        foreach (var portal in entry.Portals)
        {
            var distanceSquared = Vector2.DistanceSquared(position, portal.Center);
            if (distanceSquared > radius * radius ||
                !CMUZLevelOpeningCache.IsOpeningEdgeTile(grid, portal.Tile, local, false, _map, TilDefMan))
                continue;

            _probeOpeningCandidates.Add((portal.Center, MathF.Sqrt(distanceSquared)));
            if (_probeOpeningCandidates.Count > MaxProbeOpeningLosChecks)
                break;
        }
        return true;
    }
}
