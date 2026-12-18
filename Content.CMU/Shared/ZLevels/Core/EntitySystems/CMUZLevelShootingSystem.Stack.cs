using System.Numerics;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public sealed partial class CMUZLevelShootingSystem
{
    // Limits the amount of tile tracing accepted from a cursor coordinate in one shot request.
    private const float MaxStackShotTraceDistance = 128f;

    [Dependency] private SharedMapSystem _shotMapLookup = default!;
    [Dependency] private SharedInteractionSystem _shotInteraction = default!;

    public bool CanSelectShotMap(EntityUid shooter, EntityUid gun, MapId target)
    {
        var source = Transform(gun).MapID;
        return TryGetShotMapOffset(source, target, out var offset) &&
            offset is < -1 or > 1 &&
            Math.Sign(offset) == GetRequestedShotOffset(shooter, requireReadyGunForLookUp: true);
    }

    private bool TryGetShotMapOffset(MapId source, MapId target, out int offset)
    {
        offset = 0;
        if (source == MapId.Nullspace || target == MapId.Nullspace ||
            !_shotMapLookup.TryGetMap(source, out var sourceMap) ||
            !_shotMapLookup.TryGetMap(target, out var targetMap) ||
            !_zLevels.TryGetZNetwork(sourceMap.Value, out var network) ||
            !_zLevels.IsMapInNetwork(network.Value, targetMap.Value))
            return false;

        var delta = (long) Comp<CMUZLevelMapComponent>(targetMap.Value).Depth -
            Comp<CMUZLevelMapComponent>(sourceMap.Value).Depth;
        if (Math.Abs(delta) >= network.Value.Comp.ZLevels.Count)
            return false;

        offset = (int) delta;
        return true;
    }

    private bool TryResolveShotOffset(EntityUid shooter, EntityUid? sourceMap, MapCoordinates source, MapCoordinates target,
        bool requireReadyGun, out int offset)
    {
        offset = GetRequestedShotOffset(shooter, requireReadyGun);
        if (source.MapId == target.MapId)
            return true;

        if (sourceMap is not { } map || Transform(map).MapID != source.MapId ||
            !TryGetShotMapOffset(source.MapId, target.MapId, out var selected) ||
            Math.Sign(selected) != offset)
            return false;

        offset = selected;
        return true;
    }

    private bool TryTraceMultiLevelShot(EntityUid shooter, EntityUid sourceMap, int offset, MapCoordinates source,
        MapCoordinates target, out Vector2 entry)
    {
        entry = source.Position;
        var distance = Vector2.Distance(source.Position, target.Position);
        if (!float.IsFinite(distance) || distance > MaxStackShotTraceDistance)
            return false;

        var count = Math.Abs(offset);
        var step = Math.Sign(offset);
        var currentMap = sourceMap;
        var currentMapId = source.MapId;
        for (var i = 1; i <= count; i++)
        {
            if (!_zLevels.TryMapOffset(sourceMap, i * step, out var next, out var nextMap))
                return false;

            var crossing = Vector2.Lerp(source.Position, target.Position, (i - 0.5f) / count);
            var floorAbove = step > 0 ? next.Value.Owner : currentMap;
            var supportingMap = step > 0 ? currentMap : next.Value.Owner;
            if (!_zLevels.IsZShotPathOpen(floorAbove, crossing, crossing, supportingMap, blockRoofs: true) ||
                (Vector2.DistanceSquared(entry, crossing) > 0.0001f &&
                !_shotInteraction.InRangeUnobstructed(new MapCoordinates(entry, currentMapId),
                    new MapCoordinates(crossing, currentMapId), range: distance,
                    collisionMask: CollisionGroup.BulletImpassable | CollisionGroup.Impassable,
                    predicate: entity => entity == shooter)))
            {
                PopupSelf(shooter, step > 0 ? "cmu-zlevel-shoot-up-blocked-floor" : "cmu-zlevel-shoot-down-blocked-floor");
                return false;
            }

            entry = crossing;
            currentMap = next.Value.Owner;
            currentMapId = nextMap.MapId;
        }

        return currentMapId == target.MapId;
    }
}
