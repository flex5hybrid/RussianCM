using System.Linq;
using System.Numerics;
using Content.Client.Actions;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Actions;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUWarriorLungePredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task PredictedContactStopsWarriorBeforeServerReply()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        NetEntity netWarrior = default;
        NetEntity netMarine = default;
        try
        {
            await Server.WaitPost(() =>
            {
                var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
                // The marine is between the Warrior and the near edge of the tank hull.
                SEntMan.SpawnAtPosition("VehicleTank", origin.Offset(new Vector2(5, 0)));
                var warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
                var marine = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(2, 0)));
                netWarrior = SEntMan.GetNetEntity(warrior);
                netMarine = SEntMan.GetNetEntity(marine);
                Server.PlayerMan.SetAttachedEntity(session, warrior);
            });
            await Pair.RunUntilSynced();

            await Client.WaitAssertion(() =>
            {
                var warrior = CEntMan.GetEntity(netWarrior);
                var marine = CEntMan.GetEntity(netMarine);
                var transform = Client.System<SharedTransformSystem>();
                var physics = Client.System<SharedPhysicsSystem>();
                var origin = transform.GetMapCoordinates(warrior);
                var target = transform.GetMapCoordinates(marine);
                var direction = Vector2.Normalize(target.Position - origin.Position);
                physics.SetLinearVelocity(warrior, new Vector2(-direction.Y, direction.X) * 6);
                CEntMan.EventBus.RaiseLocalEvent(warrior, new XenoLungeActionEvent
                {
                    Entity = marine,
                    Target = CEntMan.GetComponent<TransformComponent>(marine).Coordinates,
                });

                Assert.That(physics.GetMapLinearVelocity(warrior).Length(), Is.Positive);
                // Hold the server still while the predicted step reaches the moving marine.
                // No replicated pull or velocity correction can satisfy this assertion.
                var before = new PhysicsUpdateBeforeSolveEvent(true, 1f / 30f);
                CEntMan.EventBus.RaiseEvent(EventSource.Local, ref before);
                transform.SetMapCoordinates(warrior, new MapCoordinates(target.Position - direction * 0.2f, target.MapId));
                transform.SetMapCoordinates(marine, new MapCoordinates(target.Position + direction * 0.1f, target.MapId));
                var after = new PhysicsUpdateAfterSolveEvent(true, 1f / 30f);
                CEntMan.EventBus.RaiseEvent(EventSource.Local, ref after);

                Assert.That(physics.GetMapLinearVelocity(warrior).Length(), Is.LessThan(0.001f));
                Assert.That(CEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.Null);
                Assert.That(CEntMan.HasComponent<XenoLungeStunnedComponent>(marine), Is.False);
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
            await Pair.RunUntilSynced();
        }
    }

    [TestCase(3f, 0, false)]
    [TestCase(2f, 100, true)]
    [TestCase(2f, 167, true)]
    [TestCase(2f, 233, true)]
    [TestCase(2f, 300, true)]
    [TestCase(4f, 233, true)]
    [TestCase(4.9f, 200, true)]
    [TestCase(5f, 0, true)]
    [TestCase(5f, 167, true)]
    [TestCase(5f, 300, true)]
    public async Task ClientActionReplicatesOneGrabAndLateReportsCannotRestoreIt(float distance, int delayMs, bool moving)
    {
        var map = await Pair.CreateTestMap();
        var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        var aim = origin.Offset(new Vector2(distance, 0));
        var session = ServerSession!;
        var original = session.AttachedEntity;
        EntityUid warrior = default;
        EntityUid marine = default;
        NetEntity netWarrior = default;
        NetEntity netMarine = default;
        NetEntity netAction = default;
        GameTick clickTick = default;

        try
        {
            await Server.WaitPost(() =>
            {
                var maps = Server.System<SharedMapSystem>();
                for (var x = -1; x <= 8; x++)
                for (var y = -5; y <= 1; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
                marine = SEntMan.SpawnAtPosition("CMMobHuman", aim.Offset(new Vector2(0, 0.1f)));
                netWarrior = SEntMan.GetNetEntity(warrior);
                netMarine = SEntMan.GetNetEntity(marine);
                Server.PlayerMan.SetAttachedEntity(session, warrior);
                Server.System<SharedTransformSystem>().SetCoordinates(marine, aim);
            });
            await Pair.RunUntilSynced();

            // Hold the client's view at the click while the server sees a sideways sprint.
            const float speed = 5f;
            var delayTicks = (int) Math.Round(delayMs * SGameTiming.TickRate / 1000.0);
            for (var i = 1; i <= delayTicks; i++)
            {
                var position = aim.Offset(new Vector2(0, -speed * i / SGameTiming.TickRate));
                await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(marine, position));
                await Server.WaitRunTicks(1);
            }

            await Client.WaitPost(() =>
            {
                var actions = Client.System<ActionsSystem>();
                var action = actions.GetActions(CEntMan.GetEntity(netWarrior)).Single(a => actions.GetEvent(a) is XenoLungeActionEvent);
                netAction = CEntMan.GetNetEntity(action);
                var position = CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(netMarine)).Coordinates;
                clickTick = Client.System<SharedRMCLagCompensationSystem>().GetLastRealTick(null);
                var input = new RequestPerformActionEvent(netAction, netMarine, CEntMan.GetNetCoordinates(position), clickTick);
                CEntMan.RaisePredictiveEvent(new CMUWarriorLungeRequest(input, Client.ResolveDependency<IGameTiming>().CurTick, CEntMan.GetNetCoordinates(position)));
            });
            for (var i = 0; i < Pair.SecondsToTicks(0.4f); i++)
            {
                if (moving)
                {
                    await Server.WaitPost(() =>
                    {
                        if (!SEntMan.HasComponent<StunnedComponent>(marine))
                            Server.System<SharedPhysicsSystem>().SetLinearVelocity(marine, new Vector2(0, -speed));
                    });
                }
                await Pair.RunTicksSync(1);
            }
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(marine));
                Assert.That(SEntMan.HasComponent<StunnedComponent>(marine), Is.True);
                var transform = Server.System<SharedTransformSystem>();
                Assert.That(transform.GetMapCoordinates(warrior).InRange(transform.ToMapCoordinates(aim), 1f), Is.True,
                    "The Warrior should stop at the crossing instead of sliding beyond it.");
            });
            await Client.WaitAssertion(() =>
            {
                var victim = CEntMan.GetEntity(netMarine);
                Assert.That(CEntMan.GetComponent<PullerComponent>(CEntMan.GetEntity(netWarrior)).Pulling, Is.EqualTo(victim));
                Assert.That(CEntMan.HasComponent<StunnedComponent>(victim), Is.True);
            });

            await Server.WaitAssertion(() =>
                Assert.That(Server.System<PullingSystem>().TryStopPull(marine, SEntMan.GetComponent<PullableComponent>(marine), warrior), Is.True));
            await Client.WaitPost(() =>
            {
                CEntMan.RaisePredictiveEvent(new XenoLungePredictedHitEvent(netMarine, clickTick));
                CEntMan.RaisePredictiveEvent(new XenoLungePredictedHitEvent(netMarine, clickTick));
            });
            await Pair.RunSeconds(0.25f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.Null);
                Assert.That(SEntMan.HasComponent<XenoLungeStunnedComponent>(marine), Is.False);
                var actions = Server.System<SharedActionsSystem>();
                Assert.That(actions.IsCooldownActive(actions.GetActions(warrior).Single(a => SEntMan.GetNetEntity(a) == netAction).Comp), Is.True);
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
            await Pair.RunUntilSynced();
        }
    }
}
