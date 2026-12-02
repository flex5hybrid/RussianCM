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
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUWarriorLungePredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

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
                CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(netAction, netMarine,
                    CEntMan.GetNetCoordinates(position), clickTick));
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
