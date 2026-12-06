using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.CMU14.ZLevels.Roof;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._RMC14.Dropship.Weapon;

public sealed partial class DropshipZLevelBreachSystem
{
    [Dependency] private AreaSystem _casAreas = default!;
    [Dependency] private SharedTransformSystem _coordinates = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private CMUSharedZLevelsSystem _decks = default!;
    [Dependency] private CMUTopDownOrdnanceSystem _ordnance = default!;

    private void UpdateDaylight(ref TileChangedEvent ev)
    {
        var torn = _tile["CMUTornRoof"].TileId;
        foreach (var change in ev.Changes)
        {
            if (change.OldTile.TypeId != torn && change.NewTile.TypeId != torn)
                continue;
            if (TryComp<CMUBreachShadowsComponent>(ev.Entity, out var links) &&
                links.Shadows.Remove(change.GridIndices, out var old))
                QueueDel(old);
            if (change.NewTile.TypeId != torn || Transform(ev.Entity).MapUid is not { } map ||
                !_decks.TryMapOffset((map, null), -1, out _, out var below))
                continue;
            var top = _map.GridTileToWorld(ev.Entity.Owner, ev.Entity.Comp, change.GridIndices);
            var position = new MapCoordinates(top.Position, below.MapId);
            if (!_map.TryFindGridAt(position, out var gridUid, out var grid) ||
                !_map.TryGetTileRef(gridUid, grid, _map.WorldToTile(gridUid, grid, position.Position), out var floor) ||
                CMUZLevelOpeningCache.IsFallThroughTile(floor.Tile, _tile) || _ordnance.HasSolidStructure(position))
                continue;
            var light = Spawn("CMUBreachDaylight", position);
            var comp = Comp<CMUBreachLightComponent>(light);
            comp.Variant = change.NewTile.Variant;
            Dirty(light, comp);
            EnsureComp<CMUBreachShadowsComponent>(ev.Entity).Shadows[change.GridIndices] = light;
        }
    }

    private void RemoveDaylight(Entity<CMUBreachShadowsComponent> ent, ref EntityTerminatingEvent ev)
    {
        foreach (var shadow in ent.Comp.Shadows.Values)
            QueueDel(shadow);
    }

    public void CarveBreach(MapCoordinates impact, int radius)
    {
        if (radius <= 0 || !_map.TryFindGridAt(impact, out var gridUid, out var grid))
            return;

        var center = _map.WorldToTile(gridUid, grid, impact.Position);
        if (!_map.TryGetTileRef(gridUid, grid, center, out var origin) || origin.Tile.IsEmpty ||
            _ordnance.IsIndestructible(impact) || _ordnance.HasSolidStructure(impact))
            return;
        MapId? lowerMap = null;
        if (Transform(gridUid).MapUid is { } map && _decks.TryMapOffset((map, null), -1, out _, out var below))
            lowerMap = below.MapId;
        var variation = _random.Next(3);
        var torn = _tile["CMUTornRoof"].TileId;
        var opened = false;
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                var pos = center + new Vector2i(x, y);
                if (x != 0 && y != 0 && lowerMap is { } lower &&
                    HasWallBelow(x, 0, lower) && HasWallBelow(0, y, lower))
                    continue;
                if (!_map.TryGetTileRef(gridUid, grid, pos, out var tileRef) || tileRef.Tile.IsEmpty)
                    continue;

                var world = _map.GridTileToWorld(gridUid, grid, pos);
                var roof = new MapCoordinates(world.Position, impact.MapId);
                if (_ordnance.HasSolidStructure(roof) || _casAreas.CMUCASRoofVeto(_coordinates.ToCoordinates(roof)) ||
                    lowerMap is { } deck && _casAreas.CMUCASRoofVeto(_coordinates.ToCoordinates(new MapCoordinates(world.Position, deck))))
                    continue;
                var previous = tileRef.Tile;
                var slot = (Math.Sign(y) + 1) * 3 + Math.Sign(x) + 1;
                if (previous.TypeId == torn)
                {
                    // A closer hit can remove a surviving brace. Overlap never restores plating.
                    var oldSlot = previous.Variant / 3;
                    var oldDistance = Math.Abs(oldSlot % 3 - 1) + Math.Abs(oldSlot / 3 - 1);
                    if (Math.Abs(Math.Sign(x)) + Math.Abs(Math.Sign(y)) >= oldDistance)
                        continue;
                }
                else if (CMUZLevelOpeningCache.IsSkyOpeningTile(previous, _tile) ||
                         ((ContentTileDefinition)_tile[previous.TypeId]).Indestructible)
                    continue;

                _map.SetTile(gridUid, grid, pos, new Tile(torn, variant: (byte)(slot * 3 + variation)));
                opened = true;
            }
        }

        if (opened)
            Spawn(BreachMarkerPrototype, impact);

        bool HasWallBelow(int dx, int dy, MapId lower)
        {
            var world = _map.GridTileToWorld(gridUid, grid, center + new Vector2i(dx, dy));
            return _ordnance.HasSolidStructure(new MapCoordinates(world.Position, lower));
        }
    }
}

[RegisterComponent]
public sealed partial class CMUBreachShadowsComponent : Component
{
    [DataField] public Dictionary<Vector2i, EntityUid> Shadows = new();
}
