using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Vehicle;
using Content.Server.CMU14.ZLevels.Lighting;
using Content.Shared._NC14.DayNightCycle;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUColonyAtmosphereTest : GameTest
{
    [Test]
    public async Task PlanetClockRespectsFixedLightMaps()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var sky = SEntMan.System<CMUZLevelAmbientLightSystem>();
            sky.ApplyPlanetDayCycle(map.MapUid, "StableGarrisonRedux", []);
            Assert.That(SEntMan.GetComponent<DayNightCycleComponent>(map.MapUid).ColonyClock, Is.True);
            sky.ApplyPlanetDayCycle(map.MapUid, "CMUCharonsCrucible", []);
            Assert.That(SEntMan.HasComponent<DayNightCycleComponent>(map.MapUid), Is.False);
        });
    }

    [Test]
    public async Task RegularRifleAndSuppressedSmgUseDifferentRanges()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            foreach (var (id, audible) in new[] { ("RMCWeaponRifleM54C", true), ("CMU14WeaponSMGMP5SD", false) })
            {
                var gun = SEntMan.SpawnEntity(id, map.GridCoords);
                try
                {
                    var report = SEntMan.GetComponent<CMUGunDistantSoundComponent>(gun);
                    Assert.That(report.MaxRange, Is.EqualTo(55f), id);
                    var shot = SEntMan.GetComponent<GunComponent>(gun).SoundGunshotModified;
                    Assert.That(shot, Is.Not.Null, id);
                    Assert.That(CMUGunDistantSoundSystem.HasDistantReport(shot), Is.EqualTo(audible), id);
                }
                finally
                {
                    SEntMan.DeleteEntity(gun);
                }
            }
        });
    }
}
