using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.IntegrationTests.CMU14.Movement;

[TestFixture]
public sealed class CMUPlayerMobCollisionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase(0.6f)]
    [TestCase(0.3f)] // Identical centers still require opposite impulses.
    public async Task BothPlayersPushApartWithoutClientCollisionReports(float rightX)
    {
        var map = await Pair.CreateTestMap();
        var otherSession = (await Server.AddDummySessions(1))[0];
        EntityUid left = default, right = default;

        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.MovementMobPushing, true);
            left = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            right = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(rightX, 0.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, left);
            Server.PlayerMan.SetAttachedEntity(otherSession, right);
        });

        // Only advance the server. Neither player's client can supply a predicted push.
        await Server.WaitRunTicks(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActorComponent>(left) && SEntMan.HasComponent<ActorComponent>(right), Is.True);
            var fixture = SEntMan.GetComponent<FixturesComponent>(left).Fixtures["rmc_mob_collision"];
            Assert.That(fixture.Contacts.Values.Any(c => c.IsTouching && c.OtherEnt(left) == right), Is.True);
            foreach (var uid in new[] { left, right })
            {
                var collision = SEntMan.GetComponent<MobCollisionComponent>(uid);
                Assert.That(collision.Colliding, Is.True, $"Player {uid} missed the server-observed contact.");
                Assert.That(collision.SpeedModifier, Is.LessThan(1f));
            }
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(left).LinearVelocity.X, Is.LessThan(0));
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(right).LinearVelocity.X, Is.GreaterThan(0));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task WalkingIntoAnotherMarineRespectsPushing(bool pushing)
    {
        var map = await Pair.CreateTestMap();
        var stationarySession = (await Server.AddDummySessions(1))[0];
        EntityUid walker = default, stationary = default;
        NetEntity netWalker = default, netStationary = default;
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.MovementMobPushing, pushing);
            var maps = Server.System<SharedMapSystem>();
            for (var x = 1; x <= 8; x++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            walker = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            stationary = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.75f, 0.5f)));
            netWalker = SEntMan.GetNetEntity(walker);
            netStationary = SEntMan.GetNetEntity(stationary);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, walker);
            Server.PlayerMan.SetAttachedEntity(stationarySession, stationary);
            var mover = SEntMan.GetComponent<InputMoverComponent>(walker);
            Server.System<SharedMoverController>().SetVelocityDirection((walker, mover), Direction.East, 0, true);
        });

        var slowed = false;
        var crossed = false;
        for (var i = 0; i < 15; i++)
        {
            await Server.WaitRunTicks(2);
            await Server.WaitPost(() =>
            {
                var walkerX = SEntMan.GetComponent<TransformComponent>(walker).LocalPosition.X;
                var targetX = SEntMan.GetComponent<TransformComponent>(stationary).LocalPosition.X;
                slowed |= SEntMan.GetComponent<MobCollisionComponent>(walker).SpeedModifier < 1f;
                crossed |= walkerX > targetX;
            });
        }

        Assert.That(slowed, Is.EqualTo(pushing), "The walker should slow down during contact when pushing is enabled.");
        Assert.That(crossed, Is.EqualTo(!pushing), "The walker should cross the other marine only when pushing is disabled.");

        await Server.WaitPost(() =>
        {
            var mover = SEntMan.GetComponent<InputMoverComponent>(walker);
            Server.System<SharedMoverController>().SetVelocityDirection((walker, mover), Direction.East, 0, false);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var walkerX = CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(netWalker)).LocalPosition.X;
            var targetX = CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(netStationary)).LocalPosition.X;
            Assert.That(walkerX > targetX, Is.EqualTo(!pushing), "The client should see the same crossing outcome.");
        });
    }
}
