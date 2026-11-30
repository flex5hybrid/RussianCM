using Content.IntegrationTests.Fixtures;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Clothing;

public sealed class CMUPlatoonLimbArmorTest : GameTest
{
    [TestCase(BodyPartType.Hand, "gloves", "AU14PVEHandsInsulatedBlackMarine", "RMCHandsM3G4")]
    [TestCase(BodyPartType.Foot, "shoes", "AU14BootsJungleFilled", "RMCBootsPMCCommandoFilled")]
    public async Task IssuedGearCushionsStrikesAndArmoredGearAlsoResistsBullets(
        BodyPartType limb, string slot, string issuedGear, string armoredGear)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var targeting = Server.System<SharedHitLocationSystem>();
            var damage = Server.System<DamageableSystem>();
            var crowbar = SSpawnAtPosition("Crowbar", map.GridCoords);
            var bullet = SSpawnAtPosition("RMCBaseBullet", map.GridCoords);
            var strike = new DamageSpecifier();
            strike.DamageDict["Blunt"] = 20;
            var shot = new DamageSpecifier();
            shot.DamageDict["Piercing"] = 20;

            FixedPoint2 Hit(EntityUid wearer, EntityUid tool, DamageSpecifier hit, DamageImpact impact)
            {
                targeting.SetForcedHit(wearer, limb);
                var applied = damage.TryChangeDamage(wearer, hit, tool: tool, impact: impact);
                Assert.That(applied, Is.Not.Null);
                return applied!.GetTotal();
            }

            (FixedPoint2 Strike, FixedPoint2 Bullet) Measure(string? gear)
            {
                var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                if (gear != null)
                {
                    var plate = SSpawnAtPosition("AU14CamoArmorM3Smooth", map.GridCoords);
                    Assert.That(inventory.TryEquip(wearer, plate, "outerClothing", silent: true, force: true), Is.True);
                    var item = SSpawnAtPosition(gear, map.GridCoords);
                    Assert.That(inventory.TryEquip(wearer, item, slot, silent: true, force: true), Is.True);
                }

                return (Hit(wearer, crowbar, strike, DamageImpact.ForMelee(strike)),
                    Hit(wearer, bullet, shot, DamageImpact.ForProjectile(shot)));
            }

            var bare = Measure(null);
            var issued = Measure(issuedGear);
            var armored = Measure(armoredGear);
            Assert.Multiple(() =>
            {
                Assert.That(issued.Strike, Is.GreaterThan(FixedPoint2.Zero).And.LessThan(bare.Strike));
                Assert.That(armored.Strike, Is.LessThan(issued.Strike));
                Assert.That(issued.Bullet, Is.EqualTo(bare.Bullet));
                Assert.That(armored.Bullet, Is.LessThan(issued.Bullet));
            });
        });
    }
}
