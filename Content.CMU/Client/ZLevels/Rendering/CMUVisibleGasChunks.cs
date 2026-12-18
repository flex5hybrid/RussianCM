using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;

namespace Content.Client.Atmos.Overlays;

/// <summary>
/// Walk the smaller of a viewport's chunk rectangle and the grid's sparse gas table.
/// The overlays retain their own exact per-tile test, including the one-tile margin.
/// </summary>
internal struct CMUVisibleGasChunks
{
    private readonly Dictionary<Vector2i, GasOverlayChunk> _chunks;
    private Dictionary<Vector2i, GasOverlayChunk>.ValueCollection.Enumerator _sparse;
    private readonly Vector2i _min;
    private readonly Vector2i _max;
    private readonly bool _dense;
    private int _x;
    private int _y;

    public CMUVisibleGasChunks(GasTileOverlayComponent grid, Box2i bounds)
    {
        _chunks = grid.Chunks;
        _min = SharedGasTileOverlaySystem.GetGasChunkIndices(bounds.BottomLeft);
        _max = SharedGasTileOverlaySystem.GetGasChunkIndices(bounds.TopRight);
        _dense = ((long) _max.X - _min.X + 1) * (_max.Y - _min.Y + 1) < _chunks.Count;
        _sparse = _dense ? default : _chunks.Values.GetEnumerator();
        _x = _min.X - 1;
        _y = _min.Y;
    }

    public readonly CMUVisibleGasChunks GetEnumerator() => this;
    public GasOverlayChunk Current { get; private set; } = default!;

    public bool MoveNext()
    {
        if (!_dense)
        {
            while (_sparse.MoveNext())
            {
                var chunk = _sparse.Current;
                var index = chunk.Index;
                if (index.X < _min.X || index.X > _max.X || index.Y < _min.Y || index.Y > _max.Y)
                    continue;

                Current = chunk;
                return true;
            }
            return false;
        }

        while (_y <= _max.Y)
        {
            if (++_x > _max.X)
            {
                _x = _min.X;
                if (++_y > _max.Y)
                    break;
            }

            if (!_chunks.TryGetValue(new Vector2i(_x, _y), out var chunk))
                continue;
            Current = chunk;
            return true;
        }
        return false;
    }
}
