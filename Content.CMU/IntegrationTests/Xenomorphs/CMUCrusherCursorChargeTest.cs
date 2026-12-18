using System.Linq;
using System.Numerics;
using Content.Client.Actions;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Movement;
using Content.Shared._RMC14.Xenonids.Charge.CursorCharge;
using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUCrusherCursorChargeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase(true)]
    [TestCase(false)]
    public async Task ChargeMovesWithoutASeparateSteeringMessage(bool sendAim)
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        EntityUid charger = default;
        NetEntity netCharger = default;

        try
        {
            await Server.WaitPost(() =>
            {
                charger = SEntMan.SpawnAtPosition("RMCXenoCrusherCharger", map.GridCoords.Offset(new Vector2(0.5f)));
                Server.System<SharedTransformSystem>().SetWorldRotation(charger, Vector2.UnitX.ToWorldAngle());
                netCharger = SEntMan.GetNetEntity(charger);
                Server.PlayerMan.SetAttachedEntity(session, charger);
            });
            await Pair.RunUntilSynced();

            await Client.WaitPost(() =>
            {
                var clientCharger = CEntMan.GetEntity(netCharger);
                var actions = Client.System<ActionsSystem>();
                var action = actions.GetActions(clientCharger).Single(a => actions.GetEvent(a) is XenoCursorChargingActionEvent);
                var tick = Client.System<SharedRMCLagCompensationSystem>().GetLastRealTick(null);
                var aim = CEntMan.GetComponent<TransformComponent>(clientCharger).Coordinates.Offset(Vector2.UnitY * 4);
                var request = sendAim
                    ? new RequestPerformActionEvent(CEntMan.GetNetEntity(action), CEntMan.GetNetCoordinates(aim), tick)
                    : new RequestPerformActionEvent(CEntMan.GetNetEntity(action), tick);
                CEntMan.RaisePredictiveEvent(request);
            });
            await Pair.RunSeconds(0.2f);

            await Server.WaitAssertion(() =>
            {
                var state = SEntMan.GetComponent<XenoChargerStateComponent>(charger);
                Assert.That(state.MoveState, Is.EqualTo(XenoChargerMoveState.Charging));
                var velocity = Server.System<SharedPhysicsSystem>().GetMapLinearVelocity(charger);
                var expected = sendAim ? Vector2.UnitY : Vector2.UnitX;
                Assert.That(Vector2.Dot(velocity, expected), Is.GreaterThan(0.1f));
                Assert.That(Vector2.Dot(velocity, new Vector2(expected.Y, expected.X)), Is.EqualTo(0f).Within(0.01f));
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
            await Pair.RunUntilSynced();
        }
    }
}
