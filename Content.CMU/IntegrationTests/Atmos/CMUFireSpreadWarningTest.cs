using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Atmos;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Sprite;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Atmos;

[TestFixture]
public sealed class CMUFireSpreadWarningTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task BlueFireShowsHarmlessBlueEmbersBeforeIgnition()
    {
        var map = await Pair.CreateTestMap();
        EntityUid marker = default;
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var source = SSpawnAtPosition("RMCTileFireBlue", map.GridCoords);
            SEntMan.EnsureComponent<CMUAllowFireSpreadComponent>(source);
            var spread = SEntMan.EnsureComponent<CMUSpreadingFireComponent>(source);
            spread.NextSpread = SGameTiming.CurTime + CMUSpreadingFireSystem.WarningDuration;
            Server.System<CMUSpreadingFireSystem>().Update(0);

            marker = SEntMan.QueryEntities<CMUFireSpreadWarningComponent>().Single().Owner;
            Assert.That(SComp<SpriteColorComponent>(marker).Color,
                Is.EqualTo(SComp<RMCIgniteOnCollideComponent>(source).BurnColor));
            Assert.That(SEntMan.HasComponent<RMCIgniteOnCollideComponent>(marker), Is.False);
        });

        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(marker), Is.True);
            Assert.That(SEntMan.QueryEntities<TileFireComponent>().Count(), Is.EqualTo(1));
        });
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(marker), Is.True);
            Assert.That(SEntMan.QueryEntities<TileFireComponent>().Count(), Is.EqualTo(2));
        });
    }
}
