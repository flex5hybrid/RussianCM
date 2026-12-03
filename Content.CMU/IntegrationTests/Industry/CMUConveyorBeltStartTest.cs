using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Automation;
using Content.Shared.Conveyor;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU.Industry;

public sealed class CMUConveyorBeltStartTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task SlowBeltStartsOffAndCanBeStarted()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            for (var x = 0; x <= 1; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var slow = SSpawnAtPosition("RUMCConveyorBeltTile", map.GridCoords);
            var fast = SSpawnAtPosition("RUMCConveyorBeltTileFast", map.GridCoords.Offset(new Vector2(1, 0)));
            Assert.That(SComp<ConveyorComponent>(slow).State, Is.EqualTo(ConveyorState.Off), "the conveyor belt should start inactive");
            Assert.That(SComp<ConveyorComponent>(fast).State, Is.EqualTo(ConveyorState.Forward), "the fast belt still starts running");

            var belts = Server.System<ConveyorBeltSystem>();
            belts.SetRunning(slow, true);
            Assert.That(SComp<ConveyorComponent>(slow).State, Is.EqualTo(ConveyorState.Forward));
            belts.SetRunning(slow, false);
            Assert.That(SComp<ConveyorComponent>(slow).State, Is.EqualTo(ConveyorState.Off));
        });
    }
}
