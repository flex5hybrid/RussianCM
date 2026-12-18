using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Input;
using Content.Shared.Throwing;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Throwing;

public sealed class CMUHandThrowPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ThrowKeyReleasesItemBeforeServerTicks()
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default, item = default;
        NetEntity userNet = default, itemNet = default;
        await Server.WaitAssertion(() =>
        {
            user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            item = SEntMan.SpawnEntity("CMPen", map.GridCoords);
            userNet = SEntMan.GetNetEntity(user);
            itemNet = SEntMan.GetNetEntity(item);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(user, item), Is.True);
        });
        await Pair.RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            var actor = CEntMan.GetEntity(userNet);
            var pen = CEntMan.GetEntity(itemNet);
            var aim = CEntMan.GetComponent<TransformComponent>(actor).Coordinates.Offset(new Vector2(4, 0));
            var timing = Client.ResolveDependency<IGameTiming>();
            var input = Client.ResolveDependency<IInputManager>();
            var key = ContentKeyFunctions.ThrowItemInHand;
            var message = new ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction,
                input.NetworkBindMap.KeyFunctionID(key), aim, default, BoundKeyState.Down, EntityUid.Invalid);
            Client.System<InputSystem>().HandleInputCommand(Client.PlayerMan.LocalSession!, key, message);

            Assert.That(Client.System<SharedHandsSystem>().IsHolding(actor, pen), Is.False);
            Assert.That(CEntMan.GetComponent<ThrownItemComponent>(pen).Thrower, Is.EqualTo(actor));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(Server.System<SharedHandsSystem>().IsHolding(user, item), Is.False));
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(
            Client.System<SharedHandsSystem>().IsHolding(CEntMan.GetEntity(userNet), CEntMan.GetEntity(itemNet)), Is.False));
    }
}
