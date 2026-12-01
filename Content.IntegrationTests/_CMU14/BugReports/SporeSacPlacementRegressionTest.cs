using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions.Components;
using Content.Shared.CMU14.Xenomorphs.Pathogen.SporeSac;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class SporeSacPlacementRegressionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task IntactBarricadeBlocksPlantingAcrossItsEdge()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(0, 1), floor);
            var source = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(0, 1));
            var popper = SEntMan.SpawnEntity("CMU14XenoPopper", source);
            var barrier = SEntMan.SpawnEntity("CMBarricadeMetal", source);
            var action = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var actionComp = SEntMan.AddComponent<ActionComponent>(action);
            var target = maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero);
            bool TryPlace()
            {
                var ev = new CMUXenoSporeSacActionEvent { Performer = popper, Target = target, Action = (action, actionComp) };
                SEntMan.EventBus.RaiseLocalEvent(popper, ev);
                return ev.Handled;
            }

            Assert.That(TryPlace(), Is.False);
            SEntMan.DeleteEntity(barrier);
            Assert.That(TryPlace(), Is.True);
            SEntMan.DeleteEntity(popper);
            SEntMan.DeleteEntity(action);
        });
    }

    [TestCase(1, 1, false, true, TestName = "OpenDiagonalFloorInSight")]
    [TestCase(2, 0, false, true, 1f, TestName = "OpenFloorAtOneAndAHalfTiles")]
    [TestCase(2, 0, false, false, 0.99f, TestName = "OpenFloorJustBeyondReach")]
    [TestCase(1, 1, true, false, TestName = "FloorBehindWall")]
    [TestCase(1, 0, true, false, TestName = "OnTheWallItself")]
    [TestCase(0, 1, false, false, TestName = "IntoSpace")]
    public async Task PopperOnlyPlantsSacsWhereItCanReach(int x, int y, bool wall, bool expected, float casterX = 0.75f)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(1, 0), floor);
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(2, 0), floor);
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(1, 1), floor);

            if (wall)
                SEntMan.SpawnEntity("WallSolid", maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(1, 0)));

            // Offset the caster so the diagonal ray crosses the wall tile before reaching (1,1).
            var popper = SEntMan.SpawnEntity("CMU14XenoPopper", map.GridCoords.Offset(new Vector2(casterX, 0.5f)));
            var action = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var actionComp = SEntMan.AddComponent<ActionComponent>(action);
            var ev = new CMUXenoSporeSacActionEvent
            {
                Performer = popper,
                Target = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)),
                Action = (action, actionComp),
            };
            SEntMan.EventBus.RaiseLocalEvent(popper, ev);

            Assert.That(ev.Handled, Is.EqualTo(expected));
            Assert.That(SEntMan.GetComponent<CMUXenoSporeSacComponent>(popper).PendingCoords.HasValue, Is.EqualTo(expected));

            // don't let the placement doafter finish during pool teardown
            SEntMan.DeleteEntity(popper);
            SEntMan.DeleteEntity(action);
        });
    }
}
