using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared.Body.Part;
using Content.Shared.Clothing;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Electrocution;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Clothing;

public sealed class CMULasalleGearTest : GameTest
{
    [TestCase(BodyPartType.Torso, true)]
    [TestCase(BodyPartType.Hand, true)]
    [TestCase(BodyPartType.Foot, true)]
    [TestCase(BodyPartType.Leg, true)]
    [TestCase(BodyPartType.Head, false)]
    public async Task ContainmentSuitCoversEverythingButTheHead(BodyPartType limb, bool covered)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var targeting = Server.System<SharedHitLocationSystem>();
            var damage = Server.System<DamageableSystem>();
            var crowbar = SSpawnAtPosition("Crowbar", map.GridCoords);
            var strike = new DamageSpecifier();
            strike.DamageDict["Blunt"] = 20;

            FixedPoint2 Measure(bool suit)
            {
                var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                if (suit)
                {
                    var item = SSpawnAtPosition("CMUSuitBioLasalle", map.GridCoords);
                    Assert.That(inventory.TryEquip(wearer, item, "outerClothing", silent: true, force: true), Is.True);
                }

                targeting.SetForcedHit(wearer, limb);
                var applied = damage.TryChangeDamage(wearer, strike, tool: crowbar, impact: DamageImpact.ForMelee(strike));
                Assert.That(applied, Is.Not.Null);
                return applied!.GetTotal();
            }

            var bare = Measure(false);
            var suited = Measure(true);
            if (covered)
                Assert.That(suited, Is.LessThan(bare), $"the containment suit should cushion a hit to the {limb}");
            else
                Assert.That(suited, Is.EqualTo(bare), "the containment suit leaves the head to the hood");
        });
    }

    [Test]
    public async Task LasalleGearCarriesItsStats()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            CMArmorComponent Armor(string id) => Server.ProtoMan.Index<Robust.Shared.Prototypes.EntityPrototype>(id)
                .TryGetComponent<CMArmorComponent>(out var armor, factory) ? armor! : throw new AssertionException($"{id} has no armor");

            ClothingSpeedModifierComponent Speed(string id) => Server.ProtoMan
                .Index<Robust.Shared.Prototypes.EntityPrototype>(id)
                .TryGetComponent<ClothingSpeedModifierComponent>(out var speed, factory) ? speed! : throw new AssertionException($"{id} has no speed modifier");

            Assert.Multiple(() =>
            {
                var suit = Armor("CMUSuitBioLasalle");
                Assert.That((suit.Melee, suit.Bullet, suit.ExplosionArmor, suit.Bio), Is.EqualTo((10, 10, 10, 100)));
                Assert.That(suit.CoveredZones, Does.Not.Contain(TargetBodyZone.Head));
                Assert.That(Speed("CMUSuitBioLasalle").WalkModifier, Is.EqualTo(0.88f).Within(0.001f));
                Assert.That(Speed("CMUSuitProximityHZP12").WalkModifier, Is.EqualTo(0.84f).Within(0.001f));

                var hood = Armor("CMUHoodBioLasalle");
                Assert.That((hood.Melee, hood.Bullet, hood.ExplosionArmor, hood.Bio), Is.EqualTo((10, 10, 10, 100)));
                Assert.That(Armor("CMUMaskGasLasalle").Bio, Is.EqualTo(20));
                Assert.That(Armor("CMUArmorHIG").Bio, Is.EqualTo(25));

                foreach (var id in new[] { "CMUJumpsuitHIG", "CMUJumpsuitHIGPatch", "CMUJumpsuitHIGPatchDropPouch", "CMUJumpsuitHIGPatchWebbing", "CMUJumpsuitHIGPatchWebbingHIG" })
                {
                    var jumpsuit = Armor(id);
                    Assert.That((jumpsuit.Melee, jumpsuit.Bullet, jumpsuit.ExplosionArmor, jumpsuit.Bio), Is.EqualTo((10, 10, 10, 25)), id);
                }

                foreach (var id in new[] { "CMUGlovesChemical", "CMUGlovesChemicalYellow" })
                {
                    Assert.That(Armor(id).Bio, Is.EqualTo(75), id);
                    var proto = Server.ProtoMan.Index<Robust.Shared.Prototypes.EntityPrototype>(id);
                    Assert.That(proto.TryGetComponent<InsulatedComponent>(out _, factory), id);
                }
            });
        });
    }

    [Test]
    public async Task ContainmentSuitHoldsFiveNormalItems()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var suit = SSpawnAtPosition("CMUSuitBioLasalle", map.GridCoords);
            var storage = SComp<StorageComponent>(suit);
            Assert.That(storage.MaxItemSize?.Id, Is.EqualTo("Normal"));
            Assert.That(storage.Grid, Has.Count.EqualTo(1));
            Assert.That(storage.Grid[0], Is.EqualTo(new Robust.Shared.Maths.Box2i(0, 0, 9, 1)), "the black webbing vest's five slots");
        });
    }
}
