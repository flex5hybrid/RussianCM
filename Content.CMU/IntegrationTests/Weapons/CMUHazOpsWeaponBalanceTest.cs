using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Weapons.Common;
using Content.Shared.CMU14.Weapons.Safety;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUHazOpsWeaponBalanceTest : GameTest
{
    [TestCase("AU14MagazineXMP5A6", "CMMagazineSMGM63", false)]
    [TestCase("CMMagazineRifleM54CAP", "CMMagazineSMGM63AP", true)]
    [TestCase("RMCMagazineRifleM54CWP", "RMCMagazineSMGM63WP", true)]
    [TestCase("RMCMagazineRifleM54CHEAP", "RMCMagazineSMGM63HEAP", true)]
    [TestCase("RMCMagazineRifleM54CIncendiary", "RMCMagazineSMGM63Incendiary", false)]
    public async Task XmpUsesSmgDamageAndPenetration(string magazine, string smgMagazine, bool riflePenetratesMore)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // Six tiles is past the M39's falloff threshold but still inside rifle range.
            var aim = map.GridCoords.Offset(new Vector2(6, 0));
            var target = SSpawnAtPosition(null, aim);

            (float Dps, float RangedDps, int Penetration) Fire(string weapon, string mag)
            {
                var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                var gun = SSpawnAtPosition(weapon, map.GridCoords);
                var ammo = SSpawnAtPosition(mag, map.GridCoords);
                Assert.That(Server.System<ItemSlotsSystem>().TryInsert(gun, SharedGunSystem.MagazineSlot, ammo, null), Is.True, mag);
                Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(shooter, gun), Is.True);
                Server.System<CMUGunSafetySystem>().SetSafety(gun, false, playSound: false);

                var stats = SComp<GunComponent>(gun);
                var shot = Server.System<SharedGunSystem>().AttemptShoot((gun, stats), shooter, aim);
                Assert.That(shot, Has.Count.EqualTo(1), weapon);
                var bullet = shot![0];
                var ap = new CMGetArmorPiercingEvent(target);
                SEntMan.EventBus.RaiseLocalEvent(bullet, ref ap);
                var damage = SComp<ProjectileComponent>(bullet).Damage;
                var hit = new ProjectileHitEvent(new DamageSpecifier(damage), target, shooter);
                SEntMan.EventBus.RaiseLocalEvent(bullet, ref hit);
                return (damage.GetTotal().Float() * stats.FireRateModified,
                    hit.Damage.GetTotal().Float() * stats.FireRateModified, ap.Piercing);
            }

            var xmp = Fire("AU14WeaponSMGXMP5A6HAZOPS", magazine);
            var m39 = Fire("WeaponSMGM63", smgMagazine);
            Assert.That(xmp.Dps, Is.Positive.And.LessThanOrEqualTo(m39.Dps * 1.1f));
            Assert.That(xmp.RangedDps, Is.LessThanOrEqualTo(m39.RangedDps * 1.1f));
            Assert.That(xmp.Penetration, Is.EqualTo(m39.Penetration));
            if (riflePenetratesMore)
                Assert.That(Fire("RMCWeaponRifleM54C", magazine).Penetration, Is.GreaterThan(xmp.Penetration));
        });
    }

    [Test]
    public async Task MinigunDpsIsAtMostTenPercentAboveM56InBothAmmoModes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var gau = SSpawnAtPosition("AU14SmartGunMinigunHAZOPS", map.GridCoords);
            var m56 = SSpawnAtPosition("RMCSmartGun", map.GridCoords);

            (float Dps, int Penetration) Fire(EntityUid gun, string projectile)
            {
                var bullet = SSpawnAtPosition(projectile, map.GridCoords);
                SEntMan.EventBus.RaiseLocalEvent(gun, new AmmoShotEvent { FiredProjectiles = [bullet] });
                var ap = new CMGetArmorPiercingEvent(user);
                SEntMan.EventBus.RaiseLocalEvent(bullet, ref ap);
                var damage = SComp<ProjectileComponent>(bullet).Damage.GetTotal().Float();
                return (damage * SComp<GunComponent>(gun).FireRateModified, ap.Piercing);
            }

            int CheckMode()
            {
                var baseline = Fire(m56, "CMBulletSmartGun10x30mm");
                var minigun = Fire(gau, "AU14BulletMinigunHAZOPS9mm");
                Assert.That(minigun.Dps, Is.InRange(baseline.Dps, baseline.Dps * 1.1f));
                Assert.That(minigun.Penetration, Is.EqualTo(baseline.Penetration));
                return minigun.Penetration;
            }

            var standardPenetration = CheckMode();
            SEntMan.EventBus.RaiseLocalEvent(gau, new UniqueActionEvent(user));
            SEntMan.EventBus.RaiseLocalEvent(m56, new UniqueActionEvent(user));
            Assert.That(CheckMode(), Is.GreaterThan(standardPenetration));
        });
    }
}
