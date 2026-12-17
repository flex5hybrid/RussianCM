using System.Linq;
using Content.Server._RMC14.MapInsert;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Round.Nightmare;
using Content.Shared.CMU14.Threats;
using Content.Shared._RMC14.Rules;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// How often the Charon's Crucible HIG nightmare is rolled, its player minimum, forcing it, and the lobby survivor
/// count only counting the HIG on a HIG round.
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

    [Test]
    public async Task LobbyCountsTheHIGOnlyOnAHIGRound()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        await pair.Server.WaitAssertion(() =>
        {
            var round = pair.Server.System<AuRoundSystem>();
            var forced = pair.Server.System<CMUForcedNightmareSystem>();
            Assert.That(round.SetPlanet("CMUPlanetCharonsCrucible"), Is.True);
            var small = pair.Server.ProtoMan.Index<ThirdPartyPrototype>("CMULasalleSurvSmall");

            // a plain Charon's round: the small party's 5 survivors come, its 4 HIG don't
            forced.Force(string.Empty);
            Assert.That(round.CalculateLobbyHIGCount([small]), Is.Zero);

            // a HIG round: the HIG are counted
            forced.Force("lasalle_merc");
            Assert.That(round.CalculateLobbyHIGCount([small]), Is.EqualTo(small.ScaledSpawns["HIGVigilance"]));
            forced.Force(null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TheLobbyRollIsTheRoundsNightmare()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        await pair.Server.WaitAssertion(() =>
        {
            var round = pair.Server.System<AuRoundSystem>();
            var forced = pair.Server.System<CMUForcedNightmareSystem>();
            Assert.That(round.SetPlanet("CMUPlanetCharonsCrucible"), Is.True);
            forced.Force(null);

            // the lobby rolls the nightmare and holds it, so the round starts with the one the count was made for
            var small = pair.Server.ProtoMan.Index<ThirdPartyPrototype>("CMULasalleSurvSmall");
            var counted = round.CalculateLobbyHIGCount([small]);
            var held = forced.Forced;
            Assert.That(held, Is.Not.Null, "the roll is kept for round start");
            Assert.That(counted > 0, Is.EqualTo(held!.Length > 0));

            var scenarios = round.GetSelectedPlanet()!.NightmareScenarios!;
            Assert.That(pair.Server.System<MapInsertSystem>().SelectMapScenario(scenarios), Is.EqualTo(held));
        });
        await pair.CleanReturnAsync();
    }
}
