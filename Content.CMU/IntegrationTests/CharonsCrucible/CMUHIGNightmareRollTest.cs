using System.Linq;
using Content.Server._RMC14.MapInsert;
using Content.Server.CMU14.Round.Nightmare;
using Content.Shared._RMC14.Rules;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// How often the Charon's Crucible HIG nightmare is rolled, its player minimum, and forcing it.
/// </summary>
[TestFixture]
public sealed class CMUHIGNightmareRollTest
{
    [Test]
    public async Task HIGRollsOneRoundInFiveAndCanBeForced()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var factory = pair.Server.ResolveDependency<IComponentFactory>();
            var planet = pair.Server.ProtoMan.Index<EntityPrototype>("CMUPlanetCharonsCrucible");
            Assert.That(planet.TryGetComponent<RMCPlanetMapPrototypeComponent>(out var map, factory), Is.True);
            var scenarios = map!.NightmareScenarios!;
            var scenario = scenarios.Single(s => s.ScenarioName == "lasalle_merc");
            Assert.That(scenario.ScenarioProbability, Is.EqualTo(0.2f).Within(0.0001f));

            var inserts = pair.Server.System<MapInsertSystem>();
            pair.Server.System<CMUForcedNightmareSystem>().Force(scenario.ScenarioName);
            Assert.That(inserts.SelectMapScenario(scenarios), Is.EqualTo(scenario.ScenarioName));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HIGNeverRollsBelowTheSmallBracket()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var factory = pair.Server.ResolveDependency<IComponentFactory>();
            var planet = pair.Server.ProtoMan.Index<EntityPrototype>("CMUPlanetCharonsCrucible");
            Assert.That(planet.TryGetComponent<RMCPlanetMapPrototypeComponent>(out var map, factory), Is.True);
            var scenario = map!.NightmareScenarios!.Single(s => s.ScenarioName == "lasalle_merc");

            // The nightmare needs as many players as its smallest survivor bracket, so there are always survivors.
            var smallest = scenario.Brackets.Values.Min(id => pair.Server.ProtoMan.Index(id).MinPlayers);
            Assert.That(scenario.MinPlayers, Is.EqualTo(smallest));

            // With fewer players connected than the minimum, even a certain roll is skipped.
            var inserts = pair.Server.System<MapInsertSystem>();
            var certain = scenario with { ScenarioProbability = 1f };
            Assert.That(inserts.SelectMapScenario([certain]), Is.Empty);
            Assert.That(inserts.SelectMapScenario([certain with { MinPlayers = 0 }]), Is.EqualTo(scenario.ScenarioName));

            // forcenightmare still starts it at any population.
            pair.Server.System<CMUForcedNightmareSystem>().Force(scenario.ScenarioName);
            Assert.That(inserts.SelectMapScenario([certain]), Is.EqualTo(scenario.ScenarioName));
        });
        await pair.CleanReturnAsync();
    }
}
