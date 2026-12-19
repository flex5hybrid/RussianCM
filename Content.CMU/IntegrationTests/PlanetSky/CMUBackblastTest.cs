using Content.Client.CMU14.PlanetSky;
using Content.IntegrationTests.Fixtures;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUBackblastTest : GameTest
{
    [Test]
    public async Task LaunchersIncludeRpgVariantsButExcludeOrdinaryGrenadeLaunchers()
    {
        await Client.WaitAssertion(() =>
        {
            var system = Client.System<CMUCombatParticleSystem>();
            foreach (var tube in new[] { "RuMCWeaponLauncherRPG32", "RuMCWeaponLauncherDisposable",
                         "RuMCWeaponLauncherDisposableTermobaric", "RuMCWeaponLauncherDisposableIncen",
                         "CMUExpeditionDisposableLauncher", "RMCWeaponLauncherHJRA12", "RMCWeaponLauncherM5ATL",
                         "RMCWeaponLauncherM6HBrute", "RMCWeaponLauncherL33", "CMUWeaponLauncherProdigyPZX3" })
                Assert.That(system.HasBackblast(tube), Is.True, tube);
            foreach (var other in new[] { "RMCWeaponRifleM54C", "WeaponLauncherM83", "RMCWeaponLauncherM81" })
                Assert.That(system.HasBackblast(other), Is.False, other);
        });
    }
}
