#pragma warning disable RA0002 // The fixture flips the weapon's toggle directly instead of driving the terminal UI.
using Content.Shared._RMC14.Dropship.Weapon;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.ZLevels.Ordnance;

/// <summary>
/// A CAS weapon can fire a penetrating munition with penetration switched off: no z reach, breach or rock
/// penetration, and two seconds less travel. Munitions without penetration are unaffected.
/// </summary>
[TestFixture]
public sealed class CMUPenetrationToggleTest
{
    [Test]
    public async Task PenetrationOffDropsReachAndFliesFaster()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var jdam = entMan.Spawn("CMUDropshipAmmoJDAMHE", MapCoordinates.Nullspace);
            var plain = entMan.Spawn("CMUDropshipAmmoBOFORSMagHE", MapCoordinates.Nullspace);

            try
            {
                var jdamAmmo = entMan.GetComponent<DropshipAmmoComponent>(jdam);
                var plainAmmo = entMan.GetComponent<DropshipAmmoComponent>(plain);
                var on = new DropshipWeaponComponent { CMUPenetrationDisabled = false };
                var off = new DropshipWeaponComponent();
                Assert.That(off.CMUPenetrationDisabled, Is.True, "penetration is off by default");
                var travel = jdamAmmo.TravelTime;

                Assert.That(SharedDropshipWeaponSystem.CMUHasPenetration(jdamAmmo), Is.True);
                Assert.That(SharedDropshipWeaponSystem.CMUHasPenetration(plainAmmo), Is.False);

                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveReach(on, jdamAmmo),
                    Is.EqualTo((jdamAmmo.ZLevelPenetration, jdamAmmo.BreachRadius, jdamAmmo.PenetratesRock)));
                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveReach(off, jdamAmmo), Is.EqualTo((0, 0, false)));

                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveTravelTime(on, jdamAmmo, travel), Is.EqualTo(travel));
                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveTravelTime(off, jdamAmmo, travel),
                    Is.EqualTo(travel - TimeSpan.FromSeconds(2)));
                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveTravelTime(off, jdamAmmo, TimeSpan.FromSeconds(1)),
                    Is.EqualTo(TimeSpan.Zero));

                // Nothing to switch off: the toggle changes neither reach nor speed.
                Assert.That(SharedDropshipWeaponSystem.CMUEffectiveTravelTime(off, plainAmmo, plainAmmo.TravelTime),
                    Is.EqualTo(plainAmmo.TravelTime));
            }
            finally
            {
                entMan.DeleteEntity(jdam);
                entMan.DeleteEntity(plain);
            }
        });

        await pair.CleanReturnAsync();
    }
}
