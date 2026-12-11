using Content.IntegrationTests.Fixtures;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Instruments;
using Content.Shared.UserInterface;

namespace Content.IntegrationTests.CMU14.Inventory;

public sealed class CMUInstrumentHandsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task SwappingHandsKeepsBothInstrumentsOpenUntilDropped()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var player = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, player);
            var guitar = SEntMan.SpawnEntity("AcousticGuitarInstrument", map.GridCoords);
            var flute = SEntMan.SpawnEntity("FluteInstrument", map.GridCoords);
            var hands = Server.System<SharedHandsSystem>();
            var ui = Server.System<SharedUserInterfaceSystem>();
            var activatable = Server.System<ActivatableUISystem>();

            Assert.That(hands.TryPickupAnyHand(player, guitar), Is.True);
            Assert.That(activatable.InteractUI(player, guitar), Is.True);
            Assert.That(ui.IsUiOpen(guitar, InstrumentUiKey.Key, player), Is.True);
            Assert.That(hands.TryPickupAnyHand(player, flute), Is.True);
            Assert.That(hands.IsHolding(player, flute, out var fluteHand), Is.True);
            hands.TrySetActiveHand(player, fluteHand);
            Assert.That(activatable.InteractUI(player, flute), Is.True);
            Assert.That(ui.IsUiOpen(guitar, InstrumentUiKey.Key, player), Is.True);
            Assert.That(ui.IsUiOpen(flute, InstrumentUiKey.Key, player), Is.True);

            Assert.That(hands.TryDrop(player, guitar), Is.True);
            Assert.That(ui.IsUiOpen(guitar, InstrumentUiKey.Key, player), Is.False);
            Assert.That(ui.IsUiOpen(flute, InstrumentUiKey.Key, player), Is.True);
        });
    }
}
