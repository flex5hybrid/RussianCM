#pragma warning disable RA0002 // The authored-area fixture writes AreaGridComponent state directly; AreaSystem has no seeding API.
using System.Collections.Generic;
using System.Numerics;
using Content.Server._RMC14.Dropship.Weapon;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared._RMC14.TacticalMap; // CMU14
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.ZLevels.Ordnance;

/// <summary>
/// On a z-network map the level stack decides aerial actions. Clear-sky actions (paradrop, medevac, Fulton,
/// supply drops, lasing, mortar placement, CAS marking) need every level above to be open. Falling ordnance
/// (mortar, OB, CAS) is never refused for a roof: it strikes the topmost level without an opening. Area flags
/// are ignored on the network and still apply on single-level maps.
/// </summary>
[TestFixture]
public sealed class CMUZColumnPermissionTest
{
    private const string TierThreeArea = "RMCAreaKutjevoInteriorColonyNorth";

    [Test]
    public async Task LevelStackDecidesAerialActions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var map = entMan.System<SharedMapSystem>();
            var transform = entMan.System<SharedTransformSystem>();
            var zLevels = entMan.System<CMUZLevelsSystem>();
            var areas = entMan.System<AreaSystem>();
            var ordnance = entMan.System<CMUTopDownOrdnanceSystem>();
            var weapons = entMan.System<DropshipWeaponSystem>();
            var breaches = entMan.System<DropshipZLevelBreachSystem>();
            var tileDefinitions = server.ResolveDependency<ITileDefinitionManager>();
            var plating = new Tile(tileDefinitions["Plating"].TileId);

            var caveMap = map.CreateMap(out var caveId);
            var surfaceMap = map.CreateMap(out var surfaceId);
            var skyMap = map.CreateMap(out var skyId);
            var flatMap = map.CreateMap(out var flatId);
            var network = zLevels.CreateZNetwork();

            try
            {
                var cave = map.CreateGridEntity(caveId);
                var surface = map.CreateGridEntity(surfaceId);
                var sky = map.CreateGridEntity(skyId);
                map.SetTile(cave, Vector2i.Zero, plating);
                map.SetTile(surface, Vector2i.Zero, plating);
                map.SetTile(surface, new Vector2i(10, 10), plating);
                map.SetTile(sky, new Vector2i(10, 10), plating);
                // A spare tile far away keeps the sky grid alive once the roof over (10, 10) is breached.
                map.SetTile(sky, new Vector2i(60, 60), plating);

                Assert.That(zLevels.TryAddMapsIntoZNetwork(network, new Dictionary<EntityUid, int>
                {
                    [caveMap] = -1,
                    [surfaceMap] = 0,
                    [skyMap] = 1,
                }), Is.True);

                var open = new EntityCoordinates(surface.Owner, new Vector2(0.5f, 0.5f));
                var roofed = new EntityCoordinates(surface.Owner, new Vector2(10.5f, 10.5f));
                var caveCoords = new EntityCoordinates(cave.Owner, new Vector2(0.5f, 0.5f));
                var roofedMap = new MapCoordinates(new Vector2(10.5f, 10.5f), surfaceId);
                var roofTop = new MapCoordinates(new Vector2(10.5f, 10.5f), skyId);

                // Open sky: everything is allowed.
                AssertClearSky(areas, transform, open, true, "open sky");
                Assert.That(areas.CanMortarFire(open), Is.True);
                Assert.That(areas.CanOrbitalBombard(open, out _), Is.True);

                // Under a roof: clear-sky actions are refused, falling ordnance is not.
                AssertClearSky(areas, transform, roofed, false, "under a roof");
                Assert.That(areas.CanMortarFire(roofed), Is.True);
                Assert.That(areas.CanOrbitalBombard(roofed, out var obRoofed), Is.True);
                Assert.That(obRoofed, Is.False);

                // In a cave: the surface above is a sealed level like any roof.
                AssertClearSky(areas, transform, caveCoords, false, "in a cave");
                Assert.That(areas.CanOrbitalBombard(caveCoords, out _), Is.True);

                // Falling ordnance strikes the topmost level without an opening, and views look down from it.
                Assert.That(ordnance.TryResolveImpactColumn(roofedMap, CMUTopDownOrdnanceKind.Mortar, out var mortar), Is.True);
                Assert.That(mortar!.FirstImpact!.Value.Coordinates.MapId, Is.EqualTo(skyId));
                Assert.That(mortar.Redirected, Is.True);
                Assert.That(ordnance.GetTopSurface(roofedMap).MapId, Is.EqualTo(skyId));
                Assert.That(ordnance.GetTopSurface(new MapCoordinates(new Vector2(0.5f, 0.5f), surfaceId)).MapId,
                    Is.EqualTo(surfaceId));

                // CAS: a plain munition aimed under the roof strikes the roof; a rock-penetrator in reach does not.
                var plainFlight = new AmmoInFlightComponent();
                Assert.That(weapons.CMUTryResolveRoofStrike(plainFlight, roofed, roofedMap, out var strikeAt), Is.True);
                Assert.That(strikeAt.MapId, Is.EqualTo(roofTop.MapId));
                Assert.That(weapons.CMUTryResolveRoofStrike(plainFlight, open,
                    new MapCoordinates(new Vector2(0.5f, 0.5f), surfaceId), out _), Is.False);

                // Each impact resolves its own tile: one aimed at the surface level where that level is open falls
                // to the floor below, so a spread volley can land on several levels.
                map.SetTile(cave, new Vector2i(5, 5), plating);
                var holeTarget = new MapCoordinates(new Vector2(5.5f, 5.5f), surfaceId);
                Assert.That(weapons.CMUTryResolveRoofStrike(plainFlight, transform.ToCoordinates(holeTarget), holeTarget,
                    out var fellTo), Is.True);
                Assert.That(fellTo.MapId, Is.EqualTo(caveId));

                // Target picking: only targets a munition reaches, or a roof it can breach.
                Assert.That(weapons.CanChinGunImpactAt(open, 0), Is.True);
                Assert.That(weapons.CanChinGunImpactAt(roofed, 0), Is.False);
                Assert.That(weapons.CanChinGunImpactAt(roofed, 1, 0, false), Is.False);
                Assert.That(weapons.CanChinGunImpactAt(roofed, 0, 1, false), Is.False);
                Assert.That(weapons.CanChinGunImpactAt(roofed, 1, 1, false), Is.True);
                Assert.That(weapons.CanChinGunImpactAt(caveCoords, 5, 2, false), Is.False, "rock never opens");
                Assert.That(weapons.CanChinGunImpactAt(caveCoords, 0, 0, true), Is.False);
                Assert.That(weapons.CanChinGunImpactAt(caveCoords, 1, 0, true), Is.True);

                // Breaching the roof gives the spot clear sky again.
                breaches.CarveBreach(roofTop, 0);
                AssertClearSky(areas, transform, roofed, false, "an unbreached roof");
                breaches.CarveBreach(roofTop, 1);
                AssertClearSky(areas, transform, roofed, true, "after the roof was breached");
                Assert.That(ordnance.GetTopSurface(roofedMap).MapId, Is.EqualTo(surfaceId));

                // A destroyable roof renders see-through but is still a roof: it blocks clear sky, takes the strike,
                // is what views look down on, and a breach opens it.
                var destroyable = new Tile(tileDefinitions["CMURoofDestroyable"].TileId);
                map.SetTile(surface, new Vector2i(30, 30), plating);
                map.SetTile(sky, new Vector2i(30, 30), destroyable);
                var underDestroyable = new EntityCoordinates(surface.Owner, new Vector2(30.5f, 30.5f));
                var underDestroyableMap = new MapCoordinates(new Vector2(30.5f, 30.5f), surfaceId);
                AssertClearSky(areas, transform, underDestroyable, false, "under a destroyable roof");
                Assert.That(ordnance.GetTopSurface(underDestroyableMap).MapId, Is.EqualTo(skyId));
                Assert.That(weapons.CMUTryResolveRoofStrike(plainFlight, underDestroyable, underDestroyableMap,
                    out var destroyableStrike), Is.True);
                Assert.That(destroyableStrike.MapId, Is.EqualTo(skyId));
                breaches.CarveBreach(new MapCoordinates(new Vector2(30.5f, 30.5f), skyId), 0);
                breaches.CarveBreach(new MapCoordinates(new Vector2(30.5f, 30.5f), skyId), 1);
                AssertClearSky(areas, transform, underDestroyable, true, "after the destroyable roof was breached");

                // Area flags do not decide anything on the network: a tier-3 interior area under open sky is open.
                var authoredTile = new Vector2i(20, 20);
                map.SetTile(surface, authoredTile, plating);
                var areaGrid = entMan.EnsureComponent<AreaGridComponent>(surface.Owner);
                areaGrid.Areas[authoredTile] = TierThreeArea;
                areaGrid.AreaEntities[TierThreeArea] = entMan.Spawn(TierThreeArea, MapCoordinates.Nullspace);
                var authoredCoords = new EntityCoordinates(surface.Owner, new Vector2(20.5f, 20.5f));
                Assert.That(areas.CMUAuthoredDeniesCAS(authoredCoords), Is.False);
                AssertClearSky(areas, transform, authoredCoords, true, "a flagged area on the network");

                // CMU14: the area HUD must report the actual open column even under a painted roof.
                var observer = entMan.SpawnEntity(null, authoredCoords);
                var info = entMan.EnsureComponent<AreaInfoComponent>(observer);
                Assert.That(info.LastRestrictionState?.OpenToSky, Is.True);

                // Off the network the same area still refuses: single-level maps keep their flags. The map is
                // its own grid, as planet maps are.
                Entity<MapGridComponent> flat = (flatMap, entMan.AddComponent<MapGridComponent>(flatMap));
                map.SetTile(flat, authoredTile, plating);
                var flatAreas = entMan.EnsureComponent<AreaGridComponent>(flat.Owner);
                flatAreas.Areas[authoredTile] = TierThreeArea;
                flatAreas.AreaEntities[TierThreeArea] = entMan.Spawn(TierThreeArea, MapCoordinates.Nullspace);
                var flatCoords = new EntityCoordinates(flat.Owner, new Vector2(20.5f, 20.5f));
                Assert.That(areas.CMUIsOnZNetwork(flatCoords, out _), Is.False);
                Assert.That(areas.CanCAS(flatCoords), Is.False);
                Assert.That(areas.CanParadrop(flatCoords), Is.False);
                Assert.That(areas.CanSupplyDrop(new MapCoordinates(new Vector2(20.5f, 20.5f), flatId)), Is.False);
            }
            finally
            {
                if (!entMan.Deleted(network))
                    entMan.DeleteEntity(network);

                map.DeleteMap(skyId);
                map.DeleteMap(surfaceId);
                map.DeleteMap(caveId);
                map.DeleteMap(flatId);
            }
        });

        await pair.CleanReturnAsync();
    }

    private static void AssertClearSky(AreaSystem areas, SharedTransformSystem transform, EntityCoordinates coordinates, bool expected, string where)
    {
        var mapCoordinates = transform.ToMapCoordinates(coordinates);
        Assert.Multiple(() =>
        {
            Assert.That(areas.CanParadrop(coordinates), Is.EqualTo(expected), $"paradrop, {where}");
            Assert.That(areas.CanMedevac(coordinates), Is.EqualTo(expected), $"medevac, {where}");
            Assert.That(areas.CanFulton(coordinates), Is.EqualTo(expected), $"fulton, {where}");
            Assert.That(areas.CanSupplyDrop(mapCoordinates), Is.EqualTo(expected), $"supply drop, {where}");
            Assert.That(areas.CanLase(coordinates), Is.EqualTo(expected), $"lasing, {where}");
            Assert.That(areas.CanMortarPlacement(coordinates), Is.EqualTo(expected), $"mortar placement, {where}");
            Assert.That(areas.CanCAS(coordinates), Is.EqualTo(expected), $"CAS marking, {where}");
        });
    }
}
