using System.Collections.Generic;
using System.Numerics;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Rangefinder;
using Content.Shared._RMC14.Rules;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.ZLevels.Ordnance;

/// <summary>
/// A designator aimed at open space lases the nearest floor below, seen through the opening on the user's
/// own level. Solid floors in between, or a target above the user, block it.
/// </summary>
[TestFixture]
public sealed class CMULaseThroughOpeningTest
{
    [Test]
    public async Task OpenSpaceLasesTheFloorBelow()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var map = entMan.System<SharedMapSystem>();
            var transform = entMan.System<SharedTransformSystem>();
            var zLevels = entMan.System<CMUZLevelsSystem>();
            var rangefinder = entMan.System<RangefinderSystem>();
            var tiles = server.ResolveDependency<ITileDefinitionManager>();
            var plating = new Tile(tiles["Plating"].TileId);

            var groundMap = map.CreateMap(out var groundId);
            var upperMap = map.CreateMap(out var upperId);
            var network = zLevels.CreateZNetwork();

            try
            {
                Assert.That(zLevels.TryAddMapsIntoZNetwork(network, new Dictionary<EntityUid, int>
                {
                    [groundMap] = 0,
                    [upperMap] = 1,
                }), Is.True);

                var ground = map.CreateGridEntity(groundId);
                var upper = map.CreateGridEntity(upperId);
                map.SetTile(ground, Vector2i.Zero, plating);
                map.SetTile(ground, new Vector2i(5, 5), plating);
                map.SetTile(upper, Vector2i.Zero, plating); // (5, 5) stays open on the upper level.

                var openClick = new EntityCoordinates(upper.Owner, new Vector2(5.5f, 5.5f));
                var floorClick = new EntityCoordinates(upper.Owner, new Vector2(0.5f, 0.5f));

                // Open space resolves to the floor below; a floor resolves to itself.
                var resolved = rangefinder.CMUResolveLaseTarget(openClick);
                Assert.That(transform.ToMapCoordinates(resolved).MapId, Is.EqualTo(groundId));
                Assert.That(transform.ToMapCoordinates(resolved).Position, Is.EqualTo(new Vector2(5.5f, 5.5f)));
                Assert.That(rangefinder.CMUResolveLaseTarget(floorClick), Is.EqualTo(floorClick));

                // Any level of a planet's network is surface, including open space with no grid under it.
                Assert.That(rangefinder.CMUIsLaseSurface(resolved), Is.False, "not a planet yet");
                entMan.EnsureComponent<RMCPlanetComponent>(groundMap);
                Assert.That(rangefinder.CMUIsLaseSurface(resolved), Is.True);
                Assert.That(rangefinder.CMUIsLaseSurface(new EntityCoordinates(upperMap, new Vector2(9.5f, 9.5f))), Is.True);

                // From the upper level the floor below is seen through the opening, not through a solid floor.
                var viewer = entMan.SpawnEntity(null, new MapCoordinates(new Vector2(3.5f, 3.5f), upperId));
                Assert.That(rangefinder.CMUTryGetSightPoint(viewer,
                    new MapCoordinates(new Vector2(5.5f, 5.5f), groundId), out var sight), Is.True);
                Assert.That(sight.MapId, Is.EqualTo(upperId));
                Assert.That(rangefinder.CMUTryGetSightPoint(viewer,
                    new MapCoordinates(new Vector2(0.5f, 0.5f), groundId), out _), Is.False, "solid floor above");

                // Nobody lases up through a level.
                var below = entMan.SpawnEntity(null, new MapCoordinates(new Vector2(3.5f, 3.5f), groundId));
                Assert.That(rangefinder.CMUTryGetSightPoint(below,
                    new MapCoordinates(new Vector2(5.5f, 5.5f), upperId), out _), Is.False, "looking up");
            }
            finally
            {
                if (!entMan.Deleted(network))
                    entMan.DeleteEntity(network);

                map.DeleteMap(upperId);
                map.DeleteMap(groundId);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DesignatorClickOnOpenSpaceStartsLasing()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var map = entMan.System<SharedMapSystem>();
            var zLevels = entMan.System<CMUZLevelsSystem>();
            var hands = entMan.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
            var tiles = server.ResolveDependency<ITileDefinitionManager>();
            var plating = new Tile(tiles["Plating"].TileId);

            var groundMap = map.CreateMap(out var groundId);
            var upperMap = map.CreateMap(out var upperId);
            var network = zLevels.CreateZNetwork();

            try
            {
                Assert.That(zLevels.TryAddMapsIntoZNetwork(network, new Dictionary<EntityUid, int>
                {
                    [groundMap] = 0,
                    [upperMap] = 1,
                }), Is.True);
                entMan.EnsureComponent<RMCPlanetComponent>(groundMap);

                var ground = map.CreateGridEntity(groundId);
                var upper = map.CreateGridEntity(upperId);
                for (var x = 0; x <= 8; x++)
                {
                    map.SetTile(ground, new Vector2i(x, 3), plating);
                    if (x < 5)
                        map.SetTile(upper, new Vector2i(x, 3), plating);
                }

                // The user stands on the upper deck and clicks the open space past its edge.
                var user = entMan.SpawnEntity("MobHuman", new EntityCoordinates(upper.Owner, new Vector2(2.5f, 3.5f)));
                var designator = entMan.SpawnEntity("RMCLaserDesignator", new EntityCoordinates(upper.Owner, new Vector2(2.5f, 3.5f)));
                Assert.That(hands.TryPickupAnyHand(user, designator), Is.True);

                var click = new EntityCoordinates(upper.Owner, new Vector2(6.5f, 3.5f));
                var ev = new Content.Shared.Interaction.AfterInteractEvent(user, designator, null, click, true);
                entMan.EventBus.RaiseLocalEvent(designator, ev);

                Assert.That(ev.Handled, Is.True);
                Assert.That(entMan.GetComponent<RangefinderComponent>(designator).DoAfter, Is.Not.Null,
                    "clicking open space starts lasing the floor below");
            }
            finally
            {
                if (!entMan.Deleted(network))
                    entMan.DeleteEntity(network);

                map.DeleteMap(upperId);
                map.DeleteMap(groundId);
            }
        });

        await pair.CleanReturnAsync();
    }
}
