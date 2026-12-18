using System.Numerics;
using Content.Shared._RMC14.Line;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.CMU14.Weapons;

/// <summary>Widens the flamer centre line into rows of reachable burning tiles.</summary>
public sealed partial class CMUFlameConeSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private LineSystem _line = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>
    /// The centre <paramref name="line"/> widened into an arrow, ordered by when each tile ignites. Side tiles ignite
    /// together with their row's centre tile. <paramref name="maxWidth"/> is the tank's
    /// <c>RMCFlamerTankComponent.ConeMaxWidth</c>.
    /// </summary>
    public List<LineTile> WidenToCone(EntityCoordinates start, List<LineTile> line, bool fireSpread, int maxWidth)
    {
        if (line.Count == 0)
            return line;

        var origin = _map.AlignToGrid(start);
        var frame = origin.EntityId;
        var tileSize = TryComp<MapGridComponent>(frame, out var grid) ? grid.TileSize : 1;
        Vector2 Offset(LineTile tile)
        {
            var offset = (_transform.ToCoordinates(frame, tile.Coordinates).Position - origin.Position) / tileSize;
            return new Vector2(MathF.Round(offset.X), MathF.Round(offset.Y));
        }

        var axis = Offset(line[^1]);
        if (axis.LengthSquared() < 0.01f)
            return line;

        var forward = Vector2.Normalize(axis);
        var side = new Vector2(-forward.Y, forward.X);
        // The tank's ConeMaxWidth caps the cone: 3 for standard tanks. A 5-wide (specialist or vehicle) tank
        // widens ordinary fuel to 4 and spreading fuel to 5.
        maxWidth = Math.Max(1, Math.Min(maxWidth, fireSpread ? 5 : 4));
        var maxLeft = (maxWidth - 1) / 2 + 0.5f;
        var maxRight = maxWidth / 2 + 0.5f;
        var extent = maxWidth / 2 + 1;
        var result = new List<LineTile>(line.Count * maxWidth);
        var near = 0.5f;
        for (var i = 0; i < line.Count; i++)
        {
            var tile = line[i];
            var center = Offset(tile);
            var distance = Vector2.Dot(center, forward);
            // Each tile centre belongs to exactly one band perpendicular to the shot. Scanning
            // grid cells within the band fills the spaces between adjacent diagonal rows.
            var far = i + 1 < line.Count
                ? (distance + Vector2.Dot(Offset(line[i + 1]), forward)) * 0.5f
                : distance + 0.5f;
            result.Add(tile);

            for (var x = -extent; x <= extent; x++)
            {
                for (var y = -extent; y <= extent; y++)
                {
                    if (x == 0 && y == 0)
                        continue;

                    var offset = center + new Vector2(x, y);
                    var along = Vector2.Dot(offset, forward);
                    var across = Vector2.Dot(offset, side);
                    if (along < near || along >= far)
                        continue;

                    // Each edge widens one tile per three tiles forward. Stagger the two edges by
                    // one row and start B-gel one row wider. Cardinal B rows are 2, 3, 3, 4, 5.
                    // Evaluating these slopes at the tile centre keeps the edges solid at any angle.
                    var left = (along + 0.5f + (fireSpread ? 1 : 0)) / 3f;
                    var right = left + 1f / 3f;
                    if (across < -MathF.Min(left, maxLeft) || across >= MathF.Min(right, maxRight))
                        continue;

                    var coords = origin.Offset(offset * tileSize);
                    if (_line.CanReachTile(origin, coords, hitBlocker: true))
                        result.Add(new LineTile(_transform.ToMapCoordinates(coords), tile.At));
                }
            }

            near = far;
        }

        return result;
    }
}
