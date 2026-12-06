using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Explosion;
using Content.Shared.CMU14.Clothing.GlassesStrap;
using Content.Shared.Damage;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Clothing;

[TestFixture]
public sealed class CMUGlassesStrapTest : GameTest
{
    // children of the partial-tagged roots must inherit the component
    [TestCase("ClothingEyesGlasses")]
    [TestCase("RMCSunglasses")]
    [TestCase("RMCGlassesTriMaxBlack")]
    [TestCase("RMCPrescriptionGlassesTriMaxBlackFake")]
    [TestCase("RMCHippieGlassesPink")]
    [TestCase("RMCGlassesMarineRpgOld")]
    [TestCase("RMCGlassesAviatorsSilver")]
    [TestCase("CMUGlassesSensorMateHUD")]
    [TestCase("AU14GlassesBiMex")]
    [TestCase("AU14GlassesPersonalOrange")]
    [TestCase("CMUSunglassesChrome")]
    public async Task GlassesCanBeKnockedOff(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var proto = Server.ProtoMan.Index<EntityPrototype>(id);
            Assert.That(proto.TryGetComponent<CMUKnockOffGlassesComponent>(out _, Server.EntMan.ComponentFactory), Is.True);
        });
    }

    [TestCase("RMCGogglesBallistic")]
    [TestCase("AU14GogglesM1A1Ballistic")]
    [TestCase("RMCWeldingGoggles")]
    [TestCase("RMCGlassesReagentHUDGlasses")]
    [TestCase("RMCGlassesM4SPRBattleSight")]
    [TestCase("RMCEyepatch")]
    [TestCase("CMGlassesM42ScoutSight")]
    public async Task GogglesAndSightsStayOn(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var proto = Server.ProtoMan.Index<EntityPrototype>(id);
            Assert.That(proto.TryGetComponent<CMUKnockOffGlassesComponent>(out _, Server.EntMan.ComponentFactory), Is.False);
        });
    }

    [Test]
    public async Task ExplosionThrowsOffGlassesUnlessStrapped()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var glasses = SEntMan.SpawnEntity("RMCSunglasses", map.GridCoords);
            Assert.That(inventory.TryEquip(user, glasses, "eyes", true, true), Is.True);

            var strap = SEntMan.SpawnEntity("CMUGlassesStrap", map.GridCoords);
            Server.System<SharedInteractionSystem>().InteractUsing(user, strap, glasses, map.GridCoords, checkCanInteract: false, checkCanUse: false);
            Assert.That(SEntMan.GetComponent<CMUKnockOffGlassesComponent>(glasses).Strapped, Is.True);

            Blast(user);
            Assert.That(inventory.TryGetSlotEntity(user, "eyes", out var worn) && worn == glasses, Is.True,
                "strapped glasses should stay on");

            var unstrappedUser = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var unstrapped = SEntMan.SpawnEntity("RMCSunglasses", map.GridCoords);
            Assert.That(inventory.TryEquip(unstrappedUser, unstrapped, "eyes", true, true), Is.True);
            Blast(unstrappedUser);
            Assert.That(inventory.TryGetSlotEntity(unstrappedUser, "eyes", out _), Is.False, "unstrapped glasses should come off");
        });
    }

    [Test]
    public async Task ExplosionLeavesGogglesOn()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var goggles = SEntMan.SpawnEntity("RMCGogglesBallistic", map.GridCoords);
            Assert.That(inventory.TryEquip(user, goggles, "eyes", true, true), Is.True);

            Blast(user);
            Assert.That(inventory.TryGetSlotEntity(user, "eyes", out _), Is.True);
        });
    }

    private void Blast(EntityUid target)
    {
        var position = Server.System<SharedTransformSystem>().GetMapCoordinates(target);
        var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 20 } };
        var ev = new ExplosionReceivedEvent("RMC",
            new MapCoordinates(position.Position + new System.Numerics.Vector2(2f, 0f), position.MapId), damage);
        SEntMan.EventBus.RaiseLocalEvent(target, ref ev);
    }
}
