using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Atmos;
using Content.Shared.CMU14.Fire;
using Content.Shared._RMC14.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Atmos;

[TestFixture]
public sealed class SpreadingFireTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task CompetingParentsSpreadOnceWithoutInvalidatingTheFireQuery()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            // Only three floor tiles: both parents must compete for the middle one.
            for (var x = -1; x <= 1; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var parents = new[]
            {
                SEntMan.SpawnEntity("AU14TileFire", new EntityCoordinates(map.Grid, -0.5f, 0.5f)),
                SEntMan.SpawnEntity("AU14TileFire", new EntityCoordinates(map.Grid, 1.5f, 0.5f)),
            };
            foreach (var parent in parents)
            {
                var spread = SEntMan.EnsureComponent<CMUSpreadingFireComponent>(parent);
                spread.Depth = 3;
                spread.NextSpread = TimeSpan.Zero;
            }

            var system = Server.System<CMUSpreadingFireSystem>();
            Assert.DoesNotThrow(() => system.Update(0));
            // CMU14: both parents compete for one harmless warning before the middle tile ignites.
            var warning = SEntMan.QueryEntities<CMUFireSpreadWarningComponent>().Single();
            var target = SComp<TransformComponent>(warning.Owner).Coordinates;
            Assert.That(target, Is.EqualTo(new EntityCoordinates(map.Grid, 0.5f, 0.5f)));
            Assert.That(SEntMan.QueryEntities<TileFireComponent>().Count(), Is.EqualTo(2));
            Assert.That(warning.Comp.IgniteAt, Is.EqualTo(SGameTiming.CurTime + CMUSpreadingFireSystem.WarningDuration));
            warning.Comp.IgniteAt = SGameTiming.CurTime;
            system.Update(0);
            // CMU14 end
            var fires = SEntMan.QueryEntities<TileFireComponent>().ToArray();
            Assert.That(fires, Has.Length.EqualTo(3), "The destination may only ignite once.");
            var child = fires.Single(f => !parents.Contains(f.Owner));
            var childSpread = SEntMan.GetComponent<CMUSpreadingFireComponent>(child.Owner);
            Assert.That(childSpread.Depth, Is.EqualTo(2));
            Assert.That(childSpread.NextSpread, Is.EqualTo(SGameTiming.CurTime + childSpread.SpreadEvery));
            system.Update(0);
            Assert.That(SEntMan.QueryEntities<TileFireComponent>().Count(), Is.EqualTo(3),
                "New fires must wait for their spread interval.");
        });
    }

    // CMU14: recheck the warned tile at ignition, even if the source or the floor changes.
    [TestCase(true)]
    [TestCase(false)]
    public async Task InterruptedSpreadNeverIgnitesAnotherTile(bool removeSource)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var source = SEntMan.SpawnEntity("CMUVehicleTileFire", map.GridCoords);
            SComp<CMUSpreadingFireComponent>(source).NextSpread = TimeSpan.Zero;
            var system = Server.System<CMUSpreadingFireSystem>();
            system.Update(0);
            var marker = SEntMan.QueryEntities<CMUFireSpreadWarningComponent>().Single();

            if (removeSource)
                SEntMan.DeleteEntity(source);
            else
            {
                var blocker = SEntMan.SpawnEntity("RMCTileFire", SComp<TransformComponent>(marker.Owner).Coordinates);
                Assert.That(SEntMan.HasComponent<TileFireComponent>(blocker), Is.True);
            }

            marker.Comp.IgniteAt = SGameTiming.CurTime;
            system.Update(0);
            Assert.That(SEntMan.IsQueuedForDeletion(marker.Owner), Is.True);
            Assert.That(SEntMan.QueryEntities<TileFireComponent>().Count(), Is.EqualTo(removeSource ? 0 : 2));
        });
    }
    // CMU14 end

    [TestCase("RMCTileFire", false)]
    [TestCase("RMCHijackPipeFire", false)]
    [TestCase("CMUTileFirePhoronArsonist", false)]
    [TestCase("AU14TileFire", true)]
    [TestCase("AU14SpreadTileFire", true)]
    public async Task OnlyAu14TileFiresIgniteNearbyFlammableObjects(string prototype, bool shouldIgnite)
    {
        var map = await Pair.CreateTestMap();
        EntityUid target = default;
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var fire = SEntMan.SpawnEntity(prototype, map.GridCoords);
#pragma warning disable RA0002 // Keep every tested fire alive through the same propagation interval.
            SEntMan.GetComponent<TileFireComponent>(fire).Duration = TimeSpan.FromMinutes(2);
#pragma warning restore RA0002
            // Isolate the independent object-ignition path from tile creep.
            SEntMan.EnsureComponent<CMUSpreadingFireComponent>(fire).Depth = 0;
            target = SEntMan.SpawnEntity(null, new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            var flammable = SEntMan.EnsureComponent<FlamabilityComponent>(target);
            flammable.Chance = 2; // Deterministic ignition after the system's 0.5 multiplier.
        });
        await Pair.RunSeconds(71);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<FlamabilityComponent>(target).OnFire, Is.EqualTo(shouldIgnite)));
    }
}
