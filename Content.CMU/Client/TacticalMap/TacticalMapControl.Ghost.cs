using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;

namespace Content.Client._RMC14.TacticalMap;

public sealed partial class TacticalMapControl
{
    internal (EntityUid Observer, EntityUid Grid)? GhostLocator { private get; set; }

    internal Vector2i? GetGhostTile()
    {
        if (GhostLocator is not { } locator || Texture == null ||
            !_entityManager.TryGetComponent(locator.Observer, out TransformComponent? observer) ||
            !_entityManager.TryGetComponent(locator.Grid, out TransformComponent? map) ||
            map.MapUid == null || observer.MapUid != map.MapUid ||
            !_entityManager.TryGetComponent(locator.Grid, out MapGridComponent? mapGrid))
            return null;

        // Use the displayed grid's coordinates even if the ghost is floating between grids.
        var tile = _entityManager.System<SharedMapSystem>().CoordinatesToTile(locator.Grid, mapGrid, observer.Coordinates);
        var max = _min + _delta;
        if (tile.X < _min.X || tile.Y < _min.Y || tile.X > max.X || tile.Y > max.Y)
            return null;

        return tile;
    }

    private void DrawGhostLocator(DrawingHandleScreen handle, Vector2 topLeft, float overlayScale, TimeSpan time)
    {
        if (GetGhostTile() is not { } tile)
            return;

        var center = IndicesToPosition(tile) * overlayScale + topLeft;
        var size = GetScaledBlipSize(overlayScale);
        handle.DrawCircle(center, 3 * UIScale, Color.Cyan);
        DrawPingEffect(handle, center - new Vector2(size / 2), size, overlayScale, time, Color.Cyan);
    }
}
