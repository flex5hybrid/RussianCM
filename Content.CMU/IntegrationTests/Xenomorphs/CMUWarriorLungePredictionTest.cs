using System.Linq;
using System.Numerics;
using Content.Client.Actions;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared.Actions;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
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

    [Test]
    public async Task ClientActionReplicatesOneGrabAndLateReportsCannotRestoreIt()
    {
        var map = await Pair.CreateTestMap();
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
                var origin = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
                warrior = SEntMan.SpawnAtPosition("CMXenoWarrior", origin);
                marine = SEntMan.SpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(3f, 0)));
                netWarrior = SEntMan.GetNetEntity(warrior);
                netMarine = SEntMan.GetNetEntity(marine);
                Server.PlayerMan.SetAttachedEntity(session, warrior);
            });
            await Pair.RunUntilSynced();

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
            await Pair.RunSeconds(0.5f);
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.GetComponent<PullerComponent>(warrior).Pulling, Is.EqualTo(marine)));
            await Client.WaitAssertion(() =>
                Assert.That(CEntMan.GetComponent<PullerComponent>(CEntMan.GetEntity(netWarrior)).Pulling,
                    Is.EqualTo(CEntMan.GetEntity(netMarine))));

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
