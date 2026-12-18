using Robust.Client.GameObjects;
using Robust.Shared.Maths;

namespace Content.Client.IconSmoothing;

public sealed partial class IconSmoothSystem
{
    // Reuse the game's connection keys, layer keys and corner states with a recorded neighbourhood.
    // The preview entities are never anchored to the live map.
    internal void CMUConnectPreview(EntityUid uid, int cell, Angle facing, int width,
        Dictionary<int, List<EntityUid>> neighbors)
    {
        if (!_iconSmoothQuery.TryGetComponent(uid, out var smooth) || !smooth.Enabled ||
            !_spriteQuery.TryGetComponent(uid, out var sprite))
            return;

        bool Joins(int dx, int dy)
        {
            var x = cell % width + dx;
            var y = cell / width + dy;
            if (x < 0 || y < 0 || x >= width || y >= width || !neighbors.TryGetValue(x + y * width, out var stack))
                return false;
            foreach (var other in stack)
            {
                if (_iconSmoothQuery.TryGetComponent(other, out var adjacent) && adjacent.Enabled &&
                    (smooth.SmoothKey == adjacent.SmoothKey || smooth.AdditionalKeys.Contains(adjacent.SmoothKey) ||
                     _cmIconSmoothQuery.TryComp(uid, out var cm) && cm.Smooth && _cmIconSmoothQuery.HasComp(other)))
                    return true;
            }
            return false;
        }

        var north = Joins(0, 1);
        var south = Joins(0, -1);
        var east = Joins(1, 0);
        var west = Joins(-1, 0);
        if (smooth.Mode == IconSmoothingMode.CardinalFlags)
        {
            var dirs = (north ? CardinalConnectDirs.North : 0) | (south ? CardinalConnectDirs.South : 0) |
                       (west ? CardinalConnectDirs.West : 0) | (east ? CardinalConnectDirs.East : 0);
            _sprite.LayerSetRsiState((uid, sprite), 0, $"{smooth.StateBase}{(int) dirs}");
            return;
        }
        if (smooth.Mode != IconSmoothingMode.Corners)
            return;

        static CornerFill Fill(bool ccw, bool diagonal, bool cw)
            => (ccw ? CornerFill.CounterClockwise : 0) | (diagonal ? CornerFill.Diagonal : 0) |
               (cw ? CornerFill.Clockwise : 0);

        var ne = Fill(north, Joins(1, 1), east);
        var nw = Fill(west, Joins(-1, 1), north);
        var sw = Fill(south, Joins(-1, -1), west);
        var se = Fill(east, Joins(1, -1), south);
        (ne, nw, sw, se) = facing.GetCardinalDir() switch
        {
            Direction.North => (sw, se, ne, nw),
            Direction.West => (se, ne, nw, sw),
            Direction.South => (ne, nw, sw, se),
            _ => (nw, sw, se, ne),
        };
        void Apply(CornerLayers layer, CornerFill fill)
        {
            if (_sprite.TryGetLayer(uid, layer, out _, false))
                _sprite.LayerSetRsiState((uid, sprite), layer, $"{smooth.StateBase}{(int) fill}");
        }
        Apply(CornerLayers.NE, ne);
        Apply(CornerLayers.NW, nw);
        Apply(CornerLayers.SW, sw);
        Apply(CornerLayers.SE, se);
    }
}
