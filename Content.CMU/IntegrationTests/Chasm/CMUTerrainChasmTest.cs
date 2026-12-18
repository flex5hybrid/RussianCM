using System.Numerics;
using Content.Shared._RMC14.Fireman;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.Movement.Pulling.Systems;
using Content.Client.CMU14.Chasm;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared.Chasm;
using Content.Shared.CMU14.Chasm;
using Content.Shared.Movement.Components;
using Robust.Client.Input;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.CMU14.Chasm;

public sealed class CMUTerrainChasmTest : MovementTest
{
    protected override string PlayerPrototype => "CMMobHuman";

    [Test]
    public async Task AggressiveGrabRescuesHangingPlayer()
    {
        await SpawnTarget("FloorChasmEntity");
        await Server.WaitPost(() => Transform.SetCoordinates(SPlayer,
            ToServer(TargetCoords).Offset(new Vector2(-0.35f, 0))));
        await RunTicks(5);
        await Move(DirectionFlag.East, 0.25f);
        EntityUid rescuer = default;
        await Server.WaitAssertion(() =>
        {
            var grip = SEntMan.GetComponent<CMUChasmLedgeGripComponent>(SPlayer);
            rescuer = SEntMan.SpawnEntity("CMMobHuman", grip.ReturnTo);
            Server.System<SkillsSystem>().IncrementSkill(rescuer, "RMCSkillFireman");
            Assert.That(Server.System<PullingSystem>().TryStartPull(rescuer, SPlayer), Is.True);
        });
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            var grip = SEntMan.GetComponent<CMUChasmLedgeGripComponent>(SPlayer);
            var carrier = SEntMan.GetComponent<CanFiremanCarryComponent>(rescuer);
            Assert.That(Server.System<FiremanCarrySystem>().TryAggressiveGrab((rescuer, carrier), SPlayer), Is.True);
            Assert.That(SEntMan.HasComponent<CMUChasmLedgeGripComponent>(SPlayer), Is.False);
            Assert.That(SEntMan.HasComponent<ChasmFallingComponent>(SPlayer), Is.False);
            Assert.That(Transform.GetMapCoordinates(SPlayer), Is.EqualTo(Transform.ToMapCoordinates(grip.ReturnTo)));
        });
    }

    [Test]
    public async Task WalkingPastRimAndFollowingPromptsReturnsPlayerToLedge()
    {
        await SpawnTarget("FloorChasmEntity");
        await Server.WaitPost(() => Transform.SetCoordinates(SPlayer,
            ToServer(TargetCoords).Offset(new Vector2(-0.35f, 0))));
        await RunTicks(5);
        Assert.That(HasComp<CMUChasmLedgeGripComponent>(Player), Is.False);
        Assert.That(HasComp<ChasmFallingComponent>(Player), Is.False);

        await Move(DirectionFlag.East, 0.25f);
        await Client.WaitPost(() => UiMan.ReleaseKeyboardFocus());
        for (var i = 0; i < CMUChasmLedgeGripComponent.RequiredPresses; i++)
        {
            await Client.WaitPost(() =>
            {
                var grip = CEntMan.GetComponent<CMUChasmLedgeGripComponent>(CPlayer);
                Assert.That(grip.Presses, Is.EqualTo(i));
                var key = CMUChasmLedgeInputSystem.GetKey(grip.Key);
                InputManager.KeyDown(new KeyEventArgs(key, false, false, false, false, false, 0));
                InputManager.KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
            });
            await RunTicks(6);
        }

        Assert.That(Delta(), Is.GreaterThan(0.5f));
        Assert.That(HasComp<CMUChasmLedgeGripComponent>(Player), Is.False);
        Assert.That(SEntMan.GetComponent<InputMoverComponent>(SPlayer).CanMove, Is.True);
    }
}
