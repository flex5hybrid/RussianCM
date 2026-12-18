using Content.IntegrationTests.Fixtures;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.ZLevelBuilding;

public sealed class CMURoofToolTest : GameTest
{
    [Test]
    public async Task CrowbarLiftsFlooringButLeavesRoofingIntact()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            var user = SEntMan.SpawnAttachedTo("CMMobHuman", map.GridCoords);
            var crowbar = SEntMan.SpawnAttachedTo("CMCrowbar", map.GridCoords);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(user, crowbar), Is.True);

            var target = maps.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);

            void Pry(string tile, string expected)
            {
                maps.SetTile(map.Grid, Vector2i.Zero, new Tile(tiles[tile].TileId));
                var click = new AfterInteractEvent(user, crowbar, null, target, true);
                SEntMan.EventBus.RaiseLocalEvent(crowbar, click);
                Assert.That(click.Handled, Is.EqualTo(tile != expected), tile);
                var result = maps.GetTileRef(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero);
                Assert.That(result.Tile.TypeId, Is.EqualTo(tiles[expected].TileId), tile);
            }

            string[] roofs =
            [
                "CMURoofDestroyable", "CMURoofSouthDestroyable", "CMURoofOuterHull8Destroyable",
                "CMURoofOuterHull8", "CMURoofHullColorable", "CMUGlassRoof", "CMUTornRoof",
                "CMFloorOuterHull", "CMFloorOuterHullSouth", "CMFloorOuterHullPlate",
                "CMUMohawkMidwayRoof0012ff2de7bf",
            ];
            foreach (var roof in roofs)
            {
                Assert.That(((ContentTileDefinition)tiles[roof]).DeconstructTools, Is.Empty, roof);
                Pry(roof, roof);
            }

            Pry("CMFloorSteel", "CMFloorPlating");
        });
    }
}
