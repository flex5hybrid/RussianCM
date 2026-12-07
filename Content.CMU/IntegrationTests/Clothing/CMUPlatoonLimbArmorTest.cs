using Content.IntegrationTests.Fixtures;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Clothing;

public sealed class CMUPlatoonLimbArmorTest : GameTest
{
    [TestCase(BodyPartType.Hand)]
    [TestCase(BodyPartType.Foot)]
    public async Task RifleHitsInjureExtremitiesFullyAndDownAnArmoredMarineMoreSlowly(BodyPartType limb)
    {
        var map = await Pair.CreateTestMap();
        var chestHits = 0;
        var limbHits = 0;
        await Server.WaitAssertion(() =>
        {
            var bullet = SSpawnAtPosition("BulletRifle10x24mm", map.GridCoords);
            var shot = SEntMan.GetComponent<ProjectileComponent>(bullet).Damage;
            var profile = SEntMan.GetComponent<DamageImpactProfileComponent>(bullet);
            var impact = profile.GetProjectileImpact(DamageImpact.ForProjectile(shot));
            var targeting = Server.System<SharedHitLocationSystem>();
            var damage = Server.System<DamageableSystem>();
            var inventory = Server.System<InventorySystem>();
            var state = Server.System<MobStateSystem>();
            var index = Server.System<CMUMedicalBodyIndexSystem>();
            var health = Server.System<SharedBodyPartHealthSystem>();

            int ShotsToDown(BodyPartType target)
            {
                var marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                foreach (var (item, slot) in new[] { ("AU14CamoArmorM3Smooth", "outerClothing"),
                             ("AU14PVEHandsInsulatedBlackMarine", "gloves"), ("AU14BootsJungleFilled", "shoes") })
                {
                    var gear = SSpawnAtPosition(item, map.GridCoords);
                    Assert.That(inventory.TryEquip(marine, gear, slot, silent: true, force: true), Is.True);
                }

                for (var count = 1; count <= 20; count++)
                {
                    targeting.SetForcedHit(marine, target);
                    var applied = damage.TryChangeDamage(marine, shot, tool: bullet, impact: impact);
                    if (count == 1 && target == limb)
                    {
                        var part = index.GetBodyParts(marine).Single(p =>
                            p.Comp.PartType == limb && health.GetOutstandingBodyDamage(p.Owner) > 0);
                        var tissue = SEntMan.GetComponent<BodyPartHealthComponent>(part.Owner);
                        var bodyShare = shot.GetTotal() * 0.25f;
                        Assert.Multiple(() =>
                        {
                            Assert.That(applied!.GetTotal(), Is.EqualTo(bodyShare));
                            Assert.That(damage.GetTotalDamage(marine), Is.EqualTo(bodyShare));
                            Assert.That(health.GetOutstandingBodyDamage(part.Owner), Is.EqualTo(bodyShare));
                            Assert.That(tissue.Max - tissue.Current, Is.EqualTo(shot.GetTotal()));
                            Assert.That(tissue.SeveranceDamage,
                                Is.EqualTo(DamageImpactSeverance.Calculate(shot, impact) * 0.4f));
                        });
                    }
                    if (state.IsIncapacitated(marine))
                        return count;
                }

                throw new AssertionException($"Marine was still conscious after 20 hits to the {target}.");
            }

            chestHits = ShotsToDown(BodyPartType.Torso);
            limbHits = ShotsToDown(limb);
        });
        TestContext.Out.WriteLine($"Shots to incapacitate: chest {chestHits}, {limb} {limbHits}.");
        Assert.That(limbHits, Is.GreaterThan(chestHits));
    }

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
