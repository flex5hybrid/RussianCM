using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Xenomorphs.Construction;
using Content.Shared.CMU14.Xenos;
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Interaction;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.ZLevels;

public sealed class CMUZLadderLandingTest : GameTest
{
    [TestCase("AU14NavalisSupportBeamBrown1Tile")]
    [TestCase("RUMCConcretePillar")]
    [TestCase("CMWallMetal")]
    public async Task FullHeightSupportCatchesFallingMob(string prototype)
    {
        var template = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var lower = maps.CreateMap(runMapInit: true);
            var lowerGrid = SEntMan.EnsureComponent<MapGridComponent>(lower);
            var upper = maps.CreateMap(runMapInit: true);
            SEntMan.EnsureComponent<MapGridComponent>(upper);
            var network = levels.CreateZNetwork();
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [lower] = 0, [upper] = 1 }), Is.True);
            maps.SetTile(lower, lowerGrid, Vector2i.Zero, template.Tile.Tile);
            var pos = maps.GridTileToLocal(lower, lowerGrid, Vector2i.Zero);
            SSpawnAtPosition(prototype, pos);
            var mob = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(upper, pos.Position));
            var physics = SEntMan.EnsureComponent<CMUZPhysicsComponent>(mob);
            levels.SetZLocalPosition((mob, physics), 0f);
            Assert.That(levels.DistanceToGroundAtWorldPosition((mob, physics), pos.Position, out _),
                Is.EqualTo(0f).Within(0.01f));
            SEntMan.DeleteEntity(lower);
            SEntMan.DeleteEntity(upper);
            SEntMan.DeleteEntity(network);
        });
    }

    [Test]
    public async Task ResinLadderHonorsRoofAndMapRestrictionsWithoutCreatingFloor()
    {
        var template = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var lower = maps.CreateMap(runMapInit: true);
            var lowerGrid = SEntMan.EnsureComponent<MapGridComponent>(lower);
            var upper = maps.CreateMap(runMapInit: true);
            var grid = SEntMan.EnsureComponent<MapGridComponent>(upper);
            var network = levels.CreateZNetwork();
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [lower] = 0, [upper] = 1 }), Is.True);
            var tile = Vector2i.Zero;
            maps.SetTile(lower, lowerGrid, tile, template.Tile.Tile);
            var pos = maps.GridTileToLocal(lower, lowerGrid, tile);
            var builder = SSpawnAtPosition("CMXenoHivelord", pos);
            string? Refusal()
            {
                var ev = new ResinLadderPlacementEvent(builder, pos);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
                return ev.Refusal;
            }

            maps.SetTile(upper, grid, tile, template.Tile.Tile);
            Assert.That(Refusal(), Is.Not.Null, "An intact roof must block construction.");
            maps.SetTile(upper, grid, tile, Tile.Empty);
            var policy = SEntMan.EnsureComponent<ZBuildableMapComponent>(upper);
            policy.Enabled = false;
            Assert.That(Refusal(), Is.Not.Null, "A disabled upper map must veto the pair.");
            policy.Enabled = true;
            Assert.That(Refusal(), Is.Null, "An open landing must use the human ladder placement rules.");

            var ladder = SSpawnAtPosition("CMUXenoResinLadder", pos);
            Assert.That(SComp<CMUDeployedZLevelLadderComponent>(ladder).OtherLadder, Is.Not.Null);
            Assert.That(SComp<CMUDeployedZLevelLadderComponent>(ladder).UnsupportedCollapse, Is.True);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                Assert.That(maps.TryGetTileRef(upper, grid, new Vector2i(x, y), out var floor) && !floor.Tile.IsEmpty, Is.False);
            SEntMan.DeleteEntity(lower);
            SEntMan.DeleteEntity(upper);
            SEntMan.DeleteEntity(network);
        });
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task ResinFloorUsesPlatingSupportAndPreservesAuthoredFloor(bool tornRoof, bool removeBeam)
    {
        var template = await Pair.CreateTestMap();
        EntityUid upper = default, lower = default, network = default, marker = default;
        var tile = new Vector2i(2, 2);
        var authored = tile + new Vector2i(0, 1);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            upper = maps.CreateMap(runMapInit: true);
            lower = maps.CreateMap(runMapInit: true);
            var upperGrid = SEntMan.EnsureComponent<MapGridComponent>(upper);
            var lowerGrid = SEntMan.EnsureComponent<MapGridComponent>(lower);
            maps.SetTile(lower, lowerGrid, tile, template.Tile.Tile);
            maps.SetTile(upper, upperGrid, authored, template.Tile.Tile);
            var net = levels.CreateZNetwork();
            network = net;
            Assert.That(levels.TryAddMapsIntoZNetwork(net, new() { [lower] = 0, [upper] = 1 }), Is.True);
            var opening = tornRoof
                ? new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMUTornRoof"].TileId)
                : Tile.Empty;
            maps.SetTile(upper, upperGrid, tile, opening);
            var landing = maps.GridTileToLocal(upper, upperGrid, tile);
            var policy = new ZFloorWouldBeSupported();
            Assert.That(policy.Condition(upper, landing, Direction.South), Is.False);
            SSpawnAtPosition("XenoCollapseResin", landing);
            Assert.That(maps.GetTileRef(upper, upperGrid, tile).Tile, Is.EqualTo(opening));

            var beam = SSpawnAtPosition("AU14NavalisSupportBeamBrown1Tile", maps.GridTileToLocal(lower, lowerGrid, tile));
            Assert.That(policy.Condition(upper, landing, Direction.South), Is.True);
            var resin = SSpawnAtPosition("XenoCollapseResin", landing);
            var owned = SComp<ResinFloorPatchComponent>(resin).SupportMarker;
            Assert.That(owned, Is.Not.Null);
            marker = owned!.Value;
            Assert.That(SEntMan.HasComponent<TileFloorSupportComponent>(marker), Is.True);
            var overlay = SSpawnAtPosition("XenoCollapseResin", maps.GridTileToLocal(upper, upperGrid, authored));
            Assert.That(SComp<ResinFloorPatchComponent>(overlay).SupportMarker, Is.Null);
            SEntMan.DeleteEntity(overlay);
            SEntMan.DeleteEntity(removeBeam ? beam : resin);
        });
        await RunSeconds(removeBeam ? 7f : 0.2f);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(upper);
            Assert.That(maps.GetTileRef(upper, grid, tile).Tile.IsEmpty, Is.True);
            Assert.That(maps.GetTileRef(upper, grid, authored).Tile, Is.EqualTo(template.Tile.Tile));
            Assert.That(SEntMan.EntityExists(marker), Is.False);
            SEntMan.DeleteEntity(upper);
            SEntMan.DeleteEntity(lower);
            SEntMan.DeleteEntity(network);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task UnsafeLandingKeepsClimberAndPulledBodyOnOriginalLevel(bool blockedByWall)
    {
        var upper = await Pair.CreateTestMap();
        var lower = await Pair.CreateTestMap();
        EntityUid climber = default;
        EntityUid body = default;
        EntityUid ladder = default;
        EntityUid network = default;
        EntityUid obstruction = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var createdNetwork = levels.CreateZNetwork();
            network = createdNetwork;
            Assert.That(levels.TryAddMapsIntoZNetwork(createdNetwork,
                new() { [upper.MapUid] = 0, [lower.MapUid] = -1 }), Is.True);
            maps.SetTile(upper.Grid, new Vector2i(1, 0), upper.Tile.Tile);
            maps.SetTile(upper.Grid, new Vector2i(1, 1), upper.Tile.Tile);
            maps.SetTile(lower.Grid, new Vector2i(1, 0), lower.Tile.Tile);
            climber = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(upper.Grid.Owner, new Vector2(1.5f, 0.5f)));
            body = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(upper.Grid.Owner, new Vector2(1.5f, 1.5f)));
            ladder = SSpawnAtPosition("RUMCPitLadderDown", new EntityCoordinates(upper.Grid.Owner, new Vector2(0.5f)));
            SComp<CMUZLevelLadderComponent>(ladder).Delay = TimeSpan.FromSeconds(1);
            Assert.That(Server.System<PullingSystem>().TryStartPull(climber, body), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(ladder, new ActivateInWorldEvent(climber, ladder, true));
        });

        await RunSeconds(0.25f);
        await Server.WaitAssertion(() =>
        {
            if (blockedByWall)
                obstruction = SSpawnAtPosition("WallSolid", new EntityCoordinates(lower.Grid.Owner, new Vector2(0.5f)));
            else
                Server.System<SharedMapSystem>().SetTile(lower.Grid, Vector2i.Zero, Tile.Empty);
        });
        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(climber).MapUid, Is.EqualTo(upper.MapUid),
                "A landing made unsafe during the climb must not move the climber into an opening or wall.");
            Assert.That(SComp<TransformComponent>(body).MapUid, Is.EqualTo(upper.MapUid),
                "Rejecting a climb must also leave the pulled body on its original level.");
            Server.System<SharedMapSystem>().SetTile(lower.Grid, Vector2i.Zero, lower.Tile.Tile);
            if (blockedByWall)
                SEntMan.DeleteEntity(obstruction);
            else
                SSpawnAtPosition("CMBarricadeMetal", new EntityCoordinates(lower.Grid.Owner, new Vector2(0.5f)));
            SEntMan.EventBus.RaiseLocalEvent(ladder, new ActivateInWorldEvent(climber, ladder, true));
        });

        await RunSeconds(1.25f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(climber).MapUid, Is.EqualTo(lower.MapUid));
            Assert.That(SComp<TransformComponent>(body).MapUid, Is.EqualTo(lower.MapUid),
                "Restoring a safe landing must allow both entities to use the ladder normally.");
            SEntMan.DeleteEntity(network);
        });
    }

    [Test]
    public async Task LadderTopSupportsClimbingIntoAnUpperOpening()
    {
        var lower = await Pair.CreateTestMap();
        EntityUid upper = default;
        EntityUid network = default;
        EntityUid climber = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            upper = maps.CreateMap(runMapInit: true);
            var grid = SEntMan.EnsureComponent<MapGridComponent>(upper);
            maps.SetTile(upper, grid, new Vector2i(1, 0), lower.Tile.Tile);
            var createdNetwork = levels.CreateZNetwork();
            network = createdNetwork;
            Assert.That(levels.TryAddMapsIntoZNetwork(createdNetwork,
                new() { [lower.MapUid] = 0, [upper] = 1 }), Is.True);
            var position = new EntityCoordinates(lower.Grid.Owner, new Vector2(0.5f));
            climber = SSpawnAtPosition("CMMobHuman", position);
            var ladder = SSpawnAtPosition("RUMCPitLadderUp", position);
            SComp<CMUZLevelLadderComponent>(ladder).Delay = TimeSpan.Zero;
            SEntMan.EventBus.RaiseLocalEvent(ladder, new ActivateInWorldEvent(climber, ladder, true));
        });

        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(climber).MapUid, Is.EqualTo(upper),
                "An opening supported by the ladder top is a safe landing, even without an upper floor tile.");
            SEntMan.DeleteEntity(upper);
            SEntMan.DeleteEntity(network);
        });
    }
}
