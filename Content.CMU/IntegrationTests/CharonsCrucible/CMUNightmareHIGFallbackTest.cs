using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Rules;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round;
using Content.Shared.CMU14.Threats;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// A Charon's Crucible nightmare round with no Lasalle survivor party (a mode that blacklists them, or forcenightmare
/// below 50 players or without a bracket) still wakes its HIG from the insert's spawners.
/// </summary>
[TestFixture]
public sealed class CMUNightmareHIGFallbackTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly string[] Spawners =
    [
        "CMUSpawnerLasalleVigilanceHIGOperationsCommander",
        "CMUSpawnerLasalleVigilanceHIGTeamLeader",
        "CMUSpawnerLasalleVigilanceHIGMedicalSpecialist",
        "CMUSpawnerLasalleVigilanceHIGOperator",
    ];

    [Test]
    public async Task ActiveNightmareSpawnsItsHIGWithoutASurvivorParty()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<AuRoundSystem>().SetPlanet("CMUPlanetCharonsCrucible"), Is.True);
            Server.System<CMDistressSignalRuleSystem>().ActiveNightmareScenario = "lasalle_merc";
            foreach (var spawner in Spawners)
            {
                SEntMan.SpawnAtPosition(spawner, map.GridCoords);
            }

            Server.System<CMUSurvivorScaledSpawnSystem>().ScheduleNightmareCheck(); // as when jobs are handed out
        });

        await Pair.RunSeconds(12);

        await Server.WaitAssertion(() =>
        {
            var left = 0;
            var spawners = SEntMan.EntityQueryEnumerator<CMUSurvivorScaledSpawnerComponent>();
            while (spawners.MoveNext(out _, out _))
            {
                left++;
            }

            Assert.That(left, Is.Zero, "the small bracket's 4 HIG took every Vigilance spawner");
        });
    }
}
