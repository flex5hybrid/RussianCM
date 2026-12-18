using System.Collections.Generic;
using System.Numerics;
using Content.Server._RMC14.Dropship.Weapon;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Spawners; // CMU14

namespace Content.IntegrationTests.CMU14.ZLevels.Ordnance;

[TestFixture]
public sealed class CMUDropshipBreachTest
{
    private const int Plate = 3;

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task BreachOpensOnlyItsOwnLevelWithinRadius(int radius)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var map = entMan.System<SharedMapSystem>();
            var transform = entMan.System<SharedTransformSystem>();
            var zLevels = entMan.System<CMUZLevelsSystem>();
            var ordnance = entMan.System<CMUTopDownOrdnanceSystem>();
            var breaches = entMan.System<DropshipZLevelBreachSystem>();
            var tileDefinitions = server.ResolveDependency<ITileDefinitionManager>();

            var maps = new EntityUid[5];
            var mapIds = new MapId[5];
            var grids = new Entity<MapGridComponent>[5];
            var network = zLevels.CreateZNetwork();

            try
            {
                for (var depth = 0; depth < maps.Length; depth++)
                {
                    maps[depth] = map.CreateMap(out mapIds[depth]);
                    if (depth == 0)
                        continue;

                    grids[depth] = map.CreateGridEntity(mapIds[depth]);
                    for (var x = -Plate; x <= Plate; x++)
                    {
                        for (var y = -Plate; y <= Plate; y++)
                            map.SetTile(grids[depth], new Vector2i(x, y), new Tile(tileDefinitions["Plating"].TileId));
                    }
                }

                Assert.That(zLevels.TryAddMapsIntoZNetwork(network, new Dictionary<EntityUid, int>
                {
                    [maps[0]] = 0,
                    [maps[1]] = 1,
                    [maps[2]] = 2,
                    [maps[3]] = 3,
                    [maps[4]] = 4,
                }), Is.True);

                var center = new Vector2(0.5f, 0.5f);
                breaches.CarveBreach(new MapCoordinates(center, mapIds[1]), radius);

                for (var depth = 1; depth < maps.Length; depth++)
                {
                    for (var x = -Plate; x <= Plate; x++)
                    {
                        for (var y = -Plate; y <= Plate; y++)
                        {
                            var withinRadius = radius > 0 && depth == 1 && Math.Abs(x) <= radius && Math.Abs(y) <= radius;
                            var coordinates = new MapCoordinates(center + new Vector2(x, y), mapIds[depth]);
                            Assert.That(
                                ordnance.IsOpening(coordinates),
                                Is.EqualTo(withinRadius),
                                $"Tile ({x}, {y}) at depth {depth} should be {(withinRadius ? "open" : "intact")}");
                        }
                    }
                }

                // CMU14: a second impact across the same opening must not produce more debris.
                breaches.CarveBreach(new MapCoordinates(center, mapIds[1]), radius);
                var markerCount = 0;
                var markers = entMan.EntityQueryEnumerator<DropshipZLevelBreachComponent, TransformComponent>();
                // CMU14: check the effect's position and lifetime as well as its level.
                // while (markers.MoveNext(out _, out _, out var markerTransform))
                while (markers.MoveNext(out var marker, out _, out var markerTransform))
                {
                    var markerCoordinates = transform.ToMapCoordinates(markerTransform.Coordinates);
                    if (!mapIds.Contains(markerCoordinates.MapId))
                        continue;

                    Assert.That(markerCoordinates, Is.EqualTo(new MapCoordinates(center, mapIds[1])));
                    Assert.That(entMan.GetComponent<TimedDespawnComponent>(marker).Lifetime, Is.Positive);
                    markerCount++;
                }

                // CMU14: a single plume replaces the old grid of tunnel markers.
                // var expectedMarkers = radius == 0 ? 0 : (2 * radius + 1) * (2 * radius + 1);
                var expectedMarkers = radius == 0 ? 0 : 1;
                Assert.That(markerCount, Is.EqualTo(expectedMarkers));

                if (radius == 1)
                {
                    var east = new Vector2i(1, 0);
                    var before = map.GetTileRef(grids[1].Owner, grids[1].Comp, east).Tile;
                    breaches.CarveBreach(new MapCoordinates(center + Vector2.UnitX, mapIds[1]), 1);
                    var after = map.GetTileRef(grids[1].Owner, grids[1].Comp, east).Tile;
                    Assert.That(after.TypeId, Is.EqualTo(tileDefinitions["CMUTornRoof"].TileId));
                    Assert.That(before.Variant / 3, Is.Not.EqualTo(4));
                    Assert.That(after.Variant / 3, Is.EqualTo(4), "the second hit must remove the old rim");
                    Assert.That(ordnance.IsOpening(new MapCoordinates(center + Vector2.UnitX * 2, mapIds[1])), Is.True);
                    Assert.That(ordnance.IsOpening(new MapCoordinates(center + Vector2.UnitX * 3, mapIds[1])), Is.False);
                    map.SetTile(grids[1], east, new Tile(tileDefinitions["Plating"].TileId));
                    Assert.That(ordnance.IsOpening(new MapCoordinates(center + Vector2.UnitX, mapIds[1])), Is.False);

                    // At an outside corner the footprint must clip to this roof. Both lower wall
                    // supports preserve the diagonal. Repair must also clear the projected daylight.
                    grids[0] = map.CreateGridEntity(mapIds[0]);
                    var corner = new Vector2i(-Plate, -Plate);
                    for (var x = 0; x <= 1; x++)
                    for (var y = 0; y <= 1; y++)
                        map.SetTile(grids[0], corner + new Vector2i(x, y), new Tile(tileDefinitions["Plating"].TileId));
                    var cornerCenter = (Vector2)corner + center;
                    entMan.SpawnEntity("WallSolid", new MapCoordinates(cornerCenter + Vector2.UnitX, mapIds[0]));
                    entMan.SpawnEntity("WallSolid", new MapCoordinates(cornerCenter + Vector2.UnitY, mapIds[0]));
                    breaches.CarveBreach(new MapCoordinates(cornerCenter, mapIds[1]), 1);
                    Assert.That(map.GetTileRef(grids[1].Owner, grids[1].Comp, corner).Tile.TypeId, Is.EqualTo(tileDefinitions["CMUTornRoof"].TileId));
                    Assert.That(map.GetTileRef(grids[1].Owner, grids[1].Comp, corner + Vector2i.One).Tile.TypeId, Is.EqualTo(tileDefinitions["Plating"].TileId));
                    Assert.That(map.GetTileRef(grids[1].Owner, grids[1].Comp, corner - Vector2i.One).Tile.IsEmpty, Is.True);
                    var shadows = entMan.GetComponent<CMUBreachShadowsComponent>(grids[1]);
                    Assert.That(shadows.Shadows.ContainsKey(corner), Is.True);
                    map.SetTile(grids[1], corner, new Tile(tileDefinitions["Plating"].TileId));
                    Assert.That(shadows.Shadows.ContainsKey(corner), Is.False);
                }
            }
            finally
            {
                if (!entMan.Deleted(network))
                    entMan.DeleteEntity(network);

                for (var i = 0; i < mapIds.Length; i++)
                    map.DeleteMap(mapIds[i]);
            }
        });

        await pair.CleanReturnAsync();
    }
}
