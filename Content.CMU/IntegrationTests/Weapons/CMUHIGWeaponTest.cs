using System;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Weapons.Ranged;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.CMU14.Weapons;

[TestFixture]
public sealed class CMUHIGWeaponTest : GameTest
{
    private const string Laser = "CMUWeaponSMGAM36";
    private const string Ray = "CMUBulletLaserAM36";
    private const string Pistol = "CMUWeaponPistolB92FSSuppressed";
    private const string Rifle = "RMCWeaponRifleM54CMK1Unloaded";

    [Test]
    public async Task StandardCastes()
    {
        var map = await Pair.CreateTestMap();
        var report = new StringBuilder();
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords;
            var shooter = SEntMan.SpawnAtPosition(null, origin);
            var rifle = SSpawnAtPosition(Rifle, origin);
            var laser = SSpawnAtPosition(Laser, origin);
            var pistol = SSpawnAtPosition(Pistol, origin);
            var thresholds = Server.System<MobThresholdSystem>();
            foreach (var distance in new[] { 4, 7 })
            {
                var pos = origin.Offset(new Vector2(distance, 0));
                foreach (var caste in new[]
                         {
                             "Runner", "Drone", "Sentinel", "Defender",
                             "Burrower", "Carrier", "Hivelord", "Lurker", "Spitter", "Warrior",
                         })
                {
                    // Ideal hit-to-death time, excluding reloads. Only the rifle and laser
                    // must finish each caste without reloading or overheating.
                    float TimeToKill(EntityUid gun, string ammo)
                    {
                        var target = SSpawnAtPosition("CMXeno" + caste, pos);
                        var threshold = thresholds.GetThresholdForState(target, MobState.Dead).Float();
                        var rate = SComp<GunComponent>(gun).FireRateModified;
                        var damage = Hit(origin, shooter, target, gun, ammo);
                        Assert.That(damage, Is.Positive, $"{ammo} on {caste}");
                        var count = (int) Math.Ceiling(threshold / damage);
                        report.AppendLine(FormattableString.Invariant(
                            $"HIG {distance} {caste} {ammo} {damage} {threshold} {count} {rate}"));
                        SEntMan.DeleteEntity(target);
                        if (gun == laser)
                            Assert.That(count, Is.LessThanOrEqualTo(42), caste);

                        return (count - 1) / rate;
                    }

                    var baseline = TimeToKill(rifle, "BulletRifle10x24mm");
                    var beam = TimeToKill(laser, Ray);
                    TimeToKill(pistol, "CMBulletPistol9mm");
                    // A single shot changes the Runner comparison by more than ten percentage points.
                    Assert.That(beam / baseline, Is.InRange(0.72f, 0.88f), $"{caste} at {distance} tiles");
                }
            }
        });

        TestContext.Out.WriteLine(report.ToString());
    }

    [Test]
    public async Task LaserArmorAndExtremities()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords;
            var shooter = SEntMan.SpawnAtPosition(null, origin);
            var laser = SSpawnAtPosition(Laser, origin);
            var sidearm = SSpawnAtPosition("AU14WeaponPistolRXFM5", origin);
            Assert.That(SEntMan.HasComponent<GunIDLockComponent>(sidearm), Is.True);
            const string pistolRay = "AU14RXFM5LaserShot";

            float Damage(EntityUid gun, string ray, BodyPartType part, int range, bool armored = false)
            {
                var target = SSpawnAtPosition("CMMobHuman", origin.Offset(new Vector2(range, 0)));
                if (armored)
                {
                    var inventory = Server.System<InventorySystem>();
                    Assert.That(inventory.TryEquip(target, SSpawnAtPosition("AU14CamoUSCMFatigues", origin), "jumpsuit", silent: true, force: true));
                    Assert.That(inventory.TryEquip(target, SSpawnAtPosition("AU14CamoArmorM3Smooth", origin), "outerClothing", silent: true, force: true));
                }

                Server.System<SharedHitLocationSystem>().SetForcedHit(target, part);
                var damage = Hit(origin, shooter, target, gun, ray);
                SEntMan.DeleteEntity(target);
                return damage;
            }

            Assert.That(Damage(laser, Ray, BodyPartType.Torso, 4), Is.EqualTo(28));
            Assert.That(Damage(laser, Ray, BodyPartType.Torso, 4, true), Is.EqualTo(20.85).Within(0.02));
            foreach (var limb in new[] { BodyPartType.Hand, BodyPartType.Foot })
            {
                Assert.That(Damage(laser, Ray, limb, 4), Is.EqualTo(9.25).Within(0.01));
                Assert.That(Damage(sidearm, pistolRay, limb, 4), Is.EqualTo(17).Within(0.01));
            }

            Assert.That(Damage(sidearm, pistolRay, BodyPartType.Torso, 10),
                Is.LessThan(Damage(sidearm, pistolRay, BodyPartType.Torso, 7)));
        });
    }

    private float Hit(EntityCoordinates origin, EntityUid shooter, EntityUid target, EntityUid gun, string ammo)
    {
        var shot = SSpawnAtPosition(ammo, origin);
        if (SEntMan.TryGetComponent(shot, out ProjectileComponent? projectile))
        {
            var projectiles = Server.System<SharedProjectileSystem>();
            projectiles.SetShooter(shot, projectile, shooter);
            projectile.Weapon = gun;
            SEntMan.EventBus.RaiseLocalEvent(gun, new AmmoShotEvent
            {
                FiredProjectiles = [shot],
                TargetCoordinates = SComp<TransformComponent>(target).Coordinates,
            });
            projectiles.ProjectileCollide((shot, projectile, SComp<PhysicsComponent>(shot)), target);
        }
        else
        {
            var hit = new HitscanRaycastFiredEvent
            {
                Data = new HitscanRaycastFiredData
                {
                    Shooter = shooter,
                    Gun = gun,
                    Hitscan = shot,
                    HitEntity = target,
                    ShotDirection = Vector2.UnitX,
                },
            };
            SEntMan.EventBus.RaiseLocalEvent(shot, ref hit);
            SEntMan.DeleteEntity(shot);
        }

        return Server.System<DamageableSystem>().GetTotalDamage(target).Float();
    }
}
