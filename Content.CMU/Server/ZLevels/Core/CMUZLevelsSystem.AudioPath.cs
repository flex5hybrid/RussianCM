using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Audio;
using Robust.Shared.Map;

namespace Content.Server.CMU14.ZLevels.Core;

public sealed partial class CMUZLevelsSystem
{
    internal bool CrossFloorReportsEnabled => _zLevelsEnabled && _crossZAudioEnabled;

    // The upper level owns the separating floor in both directions. Maps can also
    // carry a separate shuttle/ship grid, so inspect the grid under the source.
    private bool TryAudioOpening(EntityUid upper, Vector2 position, out Vector2 opening)
    {
        opening = position;
        if (!TryGetMapCoordinates(upper, position, out var point))
            return false;
        if (!_map.TryFindGridAt(point, out var uid, out var grid))
            return true;

        var center = _map.WorldToTile(uid, grid, position);
        if (!_map.TryGetTileRef(uid, grid, center, out var floor) ||
            CMUZLevelOpeningCache.CanLookUpThrough(floor.Tile, TilDefMan))
            return true;

        // Check the nearest stair, shaft or grate, never transparent solid roof tiles.
        var best = CrossZAudioOpeningRadius * CrossZAudioOpeningRadius;
        var found = false;
        for (var y = -1; y <= 1; y++)
        for (var x = -1; x <= 1; x++)
        {
            var adjacent = center + new Vector2i(x, y);
            if (!_map.TryGetTileRef(uid, grid, adjacent, out var tile) || tile.Tile.IsEmpty ||
                !CMUZLevelOpeningCache.CanLookUpThrough(tile.Tile, TilDefMan))
                continue;
            var candidate = _map.GridTileToWorld(uid, grid, adjacent).Position;
            var distance = Vector2.DistanceSquared(position, candidate);
            if (distance > best)
                continue;

            found = true;
            best = distance;
            opening = candidate;
        }

        return found;
    }

    internal (byte Levels, byte Barriers) AudioPath(EntityUid from, EntityUid to, Vector2 position)
    {
        if (from == to || !TryComp<CMUZLevelMapComponent>(from, out var source) ||
            !TryComp<CMUZLevelMapComponent>(to, out var target))
            return default;

        var difference = (long) target.Depth - source.Depth;
        var depth = (byte) Math.Min(8L, Math.Abs(difference));
        var step = Math.Sign(difference);
        byte barriers = 0;
        Entity<CMUZLevelMapComponent?> current = (from, source);
        for (var i = 0; i < depth; i++)
        {
            if (!TryMapOffset(current, step, out var next))
                return (depth, depth);

            var surface = step > 0 ? next.Value.Owner : current.Owner;
            if (!TryAudioOpening(surface, position, out position))
                barriers++;
            current = (next.Value.Owner, next.Value.Comp);
        }

        return (depth, barriers);
    }

    // Direct ordnance warnings still reach sealed decks, without replaying at full volume.
    private static AudioParams ProjectedAudio(AudioParams original, int depth, int barriers)
    {
        var lossDb = 4f * depth + 7f * barriers;
        return original.AddVolume(-Math.Min(32f, lossDb));
    }
}
