using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelOpeningCache
{
    /// <summary>
    /// Retain tile geometry across frames, never the result of lighting or visibility decisions.
    /// The two consumers clip it independently and own separate visibility grace periods.
    /// </summary>
    public sealed class RenderQuery
    {
        private readonly List<GridWindow> _windows = new();
        private readonly List<GridWindow> _previous = new();
        private readonly List<Box2> _rectangles = new();
        private readonly OpeningRuns _runs = new();
        private readonly List<ulong> _chunks = new();
        private Snapshot _snapshot;
        private Box2 _combined;

        private readonly record struct GridWindow(EntityUid Grid, uint Revision, GameTick Modified, Matrix3x2 Matrix,
            float TileSize, int Left, int Bottom, int Right, int Top);

        private readonly record struct Snapshot(CMUZLevelOpeningCache Cache, uint Epoch,
            MapId Map, int Limit);

        public bool Reused { get; private set; }
        public bool ReusedAcrossFrames { get; private set; }
        private uint _lastFrame;

        public bool Find(CMUZLevelOpeningCache cache, uint frame, MapId mapId, Box2 bounds,
            List<Box2> result, out Box2 combined, int limit, List<Entity<MapGridComponent>> grids,
            SharedMapSystem map, SharedTransformSystem transform, ITileDefinitionManager tiles)
        {
            Reused = ReusedAcrossFrames = false;
            result.Clear();
            if (cache.ChunkSize != DefaultChunkSize)
                return cache.TryFindOpeningBounds(mapId, bounds, result, out combined, limit, true,
                    grids, map, transform, tiles);

            grids.Clear();
            map.FindGridsIntersecting(mapId, bounds, ref grids, approx: true, includeMap: true);
            _windows.Clear();
            var min = new MapCoordinates(bounds.BottomLeft, mapId);
            var max = new MapCoordinates(bounds.TopRight, mapId);
            foreach (var grid in grids)
            {
                GetTileSearchBounds(grid, min, max, map, out var left, out var right, out var bottom, out var top);
                _windows.Add(new GridWindow(grid.Owner, cache.GridRevision(grid.Owner), grid.Comp.LastTileModifiedTick,
                    transform.GetWorldMatrix(grid.Owner), grid.Comp.TileSize, left, bottom, right, top));
            }

            // Compare the actual sampled tile windows. Slight camera rounding differences are harmless
            // when both views cover the same tiles. Moving grids and same-tick tile changes must miss.
            var key = new Snapshot(cache, cache._epoch, mapId, limit);
            if (_snapshot == key && _windows.Count == _previous.Count)
            {
                Reused = true;
                for (var i = 0; i < _windows.Count; i++)
                {
                    if (_windows[i] == _previous[i])
                        continue;

                    Reused = false;
                    break;
                }
            }

            if (!Reused)
            {
                _rectangles.Clear();
                _combined = default;
                for (var i = 0; i < grids.Count; i++)
                {
                    var window = _windows[i];
                    var start = SharedMapSystem.GetChunkIndices(new Vector2i(window.Left, window.Bottom), DefaultChunkSize);
                    var end = SharedMapSystem.GetChunkIndices(new Vector2i(window.Right, window.Top), DefaultChunkSize);
                    _runs.Reset();
                    for (var cy = start.Y; cy <= end.Y; cy++)
                    {
                        _chunks.Clear();
                        var any = false;
                        for (var cx = start.X; cx <= end.X; cx++)
                        {
                            var mask = cache.GetChunkOpenings(grids[i], new Vector2i(cx, cy), map, tiles).OpeningMask;
                            _chunks.Add(mask);
                            any |= mask != 0;
                        }

                        if (!any)
                        {
                            _runs.Reset();
                            continue;
                        }

                        if (!_runs.Append(_chunks, start.X * DefaultChunkSize, cy * DefaultChunkSize,
                                window.Left, window.Bottom, window.Right, window.Top, window.TileSize,
                                window.Matrix, limit, _rectangles))
                            break;
                    }

                    if (_rectangles.Count >= limit)
                        break;
                }

                if (_rectangles.Count > 0)
                {
                    _combined = _rectangles[0];
                    for (var i = 1; i < _rectangles.Count; i++)
                        _combined = _combined.Union(_rectangles[i]);
                }

                _previous.Clear();
                _previous.AddRange(_windows);
                _snapshot = key;
            }

            ReusedAcrossFrames = Reused && frame != _lastFrame;
            _lastFrame = frame;
            combined = _combined;
            result.AddRange(_rectangles);
            return result.Count != 0;
        }
    }

    /// <summary>Coalesce equal runs on consecutive rows, including across 8x8 chunk seams.</summary>
    internal sealed class OpeningRuns
    {
        private readonly record struct Run(int Left, int Right, int Result);
        private List<Run> _last = new();
        private List<Run> _row = new();

        public void Reset() => _last.Clear();

        public bool Append(List<ulong> chunks, int x0, int y0, int left, int bottom, int right, int top,
            float size, Matrix3x2 matrix, int limit, List<Box2> result)
        {
            // A rotated rectangle's AABB fills corners which individual tile AABBs did not.
            var merge = matrix.M12 == 0 && matrix.M21 == 0;
            for (var y = Math.Max(bottom, y0); y <= Math.Min(top, y0 + 7); y++)
            {
                _row.Clear();
                var previous = 0;
                var shift = (y - y0) * 8;
                for (var i = 0; i < chunks.Count; i++)
                {
                    var bits = (uint) (chunks[i] >> shift) & 255u;
                    var x = x0 + i * 8;
                    while (bits != 0)
                    {
                        var start = BitOperations.TrailingZeroCount(bits);
                        var length = merge ? BitOperations.TrailingZeroCount(~(bits >> start)) : 1;
                        bits &= ~(((1u << length) - 1) << start);
                        var a = Math.Max(x + start, left);
                        var b = Math.Min(x + start + length, right + 1);
                        if (b <= a)
                            continue;

                        if (merge && _row.Count > 0 && _row[^1].Right == a)
                            _row[^1] = _row[^1] with { Right = b };
                        else
                            _row.Add(new Run(a, b, -1));
                    }
                }

                for (var j = 0; j < _row.Count; j++)
                {
                    var run = _row[j];
                    while (previous < _last.Count && _last[previous].Left < run.Left)
                        previous++;

                    var bounds = matrix.TransformBox(new Box2(run.Left * size, y * size, run.Right * size, (y + 1) * size));
                    if (merge && previous < _last.Count && _last[previous].Left == run.Left &&
                        _last[previous].Right == run.Right)
                    {
                        var index = _last[previous].Result;
                        result[index] = result[index].Union(bounds);
                        _row[j] = run with { Result = index };
                    }
                    else
                    {
                        _row[j] = run with { Result = result.Count };
                        result.Add(bounds);
                        // Callers request one extra rectangle as the incomplete-geometry sentinel.
                        if (result.Count >= limit)
                            return false;
                    }
                }

                (_last, _row) = (_row, _last);
            }

            return true;
        }
    }
}
