using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Visor;
using Content.Shared.Buckle;
using Content.Shared.CMU14.Dropship.TacticalLand;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Dropship;

[TestFixture]
public sealed class CMUGunshipPilotHudReplicationTest : InteractionTest
{
    protected override string PlayerPrototype => "CMMobHuman";

    [Test]
    public async Task OnlyTheWearerReceivesTheFlightVisorHud()
    {
        EntityUid other = default;
        NetEntity otherNet = default;
        NetEntity helmetNet = default;
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(PlayerCoords);
            other = SEntMan.SpawnAttachedTo(PlayerPrototype, coords);
            otherNet = SEntMan.GetNetEntity(other);
            helmetNet = SEntMan.GetNetEntity(EquipFlightVisor(SPlayer));
            EquipFlightVisor(other);

            EntityUid EquipFlightVisor(EntityUid wearer)
            {
                var helmet = SEntMan.SpawnAttachedTo("CMArmorHelmetM30", coords);
                Assert.That(Server.System<InventorySystem>().TryEquip(wearer, helmet, "head"), Is.True);
                var slots = SEntMan.GetComponent<CycleableVisorComponent>(helmet).Containers.Count;
                for (var i = 0; i <= slots && !SEntMan.HasComponent<GunshipPilotVisorComponent>(helmet); i++)
                    SEntMan.EventBus.RaiseLocalEvent(helmet, new CycleVisorActionEvent { Performer = wearer });

                Assert.That(SEntMan.HasComponent<GunshipPilotVisorComponent>(helmet), Is.True);
                return helmet;
            }
        });

        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GunshipPilotHudComponent>(SPlayer), Is.True);
            Assert.That(SEntMan.HasComponent<GunshipPilotHudComponent>(other), Is.True);
        });
        await Client.WaitAssertion(() =>
        {
            var ownHud = CEntMan.GetComponent<GunshipPilotHudComponent>(CPlayer);
            Assert.That(CEntMan.GetNetEntity(ownHud.Visor), Is.EqualTo(helmetNet));
            Assert.That(CEntMan.TryGetEntity(otherNet, out var nearby), Is.True);
            Assert.That(CEntMan.HasComponent<GunshipPilotHudComponent>(nearby), Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<DropshipComponent>(MapData.Grid);
            var seat = SEntMan.SpawnAttachedTo("Chair", SEntMan.GetCoordinates(PlayerCoords));
            SEntMan.AddComponent<GunshipPilotSeatComponent>(seat);
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(SPlayer, SPlayer, seat), Is.True);
        });
        await RunTicks(20);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<GunshipPilotHudComponent>(CPlayer).Dropship, Is.Not.Null);
            Assert.That(CEntMan.HasComponent<GunshipPilotHudComponent>(CEntMan.GetEntity(otherNet)), Is.False);
        });
    }
}
