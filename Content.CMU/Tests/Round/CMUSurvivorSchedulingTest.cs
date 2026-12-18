using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server._RuCM.Discord;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Content.Tests;
using Moq;
using NUnit.Framework;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;

namespace Content.CMU.Tests.Round;

[TestFixture]
[NonParallelizable]
public sealed class CMUSurvivorSchedulingTest : ContentUnitTest
{
    private static readonly ProtoId<GamePresetPrototype> Preset = "DistressSignal";
    private IPrototypeManager _prototypes = default!;
    private AuRoundSystem _round = default!;
    private Dictionary<NetUserId, PlayerGameStatus> _statuses = default!;
    private int _connected = 100;

    [OneTimeSetUp]
    public void InitializePrototypes()
    {
        IoCManager.Resolve<ISerializationManager>().Initialize();
        _prototypes = IoCManager.Resolve<IPrototypeManager>();
        _prototypes.Initialize();
        _prototypes.LoadString("""
            - type: gamePreset
              id: DistressSignal
            - type: threat
              id: CMUTestThreat
              roundstartspawns: CMUTestThreatSpawn
              threatratio: 0.1
              thirdpartyratio: 0.5
            - type: partySpawn
              id: CMUTestThreatSpawn
              leadersToSpawn:
                Queen: 1
              gruntsToSpawn:
                Larva: 19
            - type: thirdParty
              id: CMUTestLargeSurvivors
              partyspawn: CMUTestLargeSurvivorSpawn
              roundstart: true
              announceAsSurvivors: true
            - type: partySpawn
              id: CMUTestLargeSurvivorSpawn
              leadersToSpawn:
                Survivor: 10
            - type: thirdParty
              id: CMUTestSmallSurvivors
              partyspawn: CMUTestSmallSurvivorSpawn
              roundstart: true
              announceAsSurvivors: true
            - type: partySpawn
              id: CMUTestSmallSurvivorSpawn
              leadersToSpawn:
                Survivor: 4
            """);
        _prototypes.ResolveResults();
    }

    [SetUp]
    public void SetUpScheduler()
    {
        var players = new Mock<IPlayerManager>();
        players.SetupGet(manager => manager.PlayerCount).Returns(() => _connected);
        ICommonSession session = Mock.Of<ICommonSession>();
        players.Setup(manager => manager.TryGetSessionById(It.IsAny<NetUserId>(), out session)).Returns(true);

        var ticker = new GameTicker();
        SetField(ticker, "_playerManager", players.Object);
        typeof(GameTicker).GetProperty(nameof(GameTicker.LobbyEnabled))!.SetValue(ticker, true);
        _statuses = (Dictionary<NetUserId, PlayerGameStatus>) typeof(GameTicker)
            .GetField("_playerGameStatuses", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ticker)!;
        for (var i = 0; i < 100; i++)
            _statuses.Add(new NetUserId(Guid.NewGuid()), PlayerGameStatus.NotReadyToPlay);

        var systems = new Mock<IEntitySystemManager>();
        systems.Setup(manager => manager.GetEntitySystem<PlatoonSpawnRuleSystem>())
            .Returns(new PlatoonSpawnRuleSystem());
        var config = new Mock<IConfigurationManager>();
        config.Setup(manager => manager.GetCVar(DiscordLinkingCVars.Required)).Returns(false);
        var discordGate = new DiscordLinkGateSystem();
        SetField(discordGate, "_config", config.Object);
        systems.Setup(manager => manager.GetEntitySystem<DiscordLinkGateSystem>()).Returns(discordGate);
        var entities = new Mock<IEntityManager>();
        entities.SetupGet(manager => manager.EntitySysManager).Returns(systems.Object);
        var tickerEntities = new Mock<EntityManager>();
        typeof(EntityManager).GetField("_entitySystemManager", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(tickerEntities.Object, systems.Object);
        SetField(ticker, "EntityManager", tickerEntities.Object);
        var random = new Mock<IRobustRandom>();
        random.Setup(value => value.Next(It.IsAny<int>())).Returns(0);

        _round = new AuRoundSystem();
        SetField(_round, "_prototypeManager", _prototypes);
        SetField(_round, "_playerManager", players.Object);
        SetField(_round, "_gameTicker", ticker);
        SetField(_round, "_entityManager", entities.Object);
        SetField(_round, "_random", random.Object);
        _round.SetPreset(_prototypes.Index(Preset));
        var state = (AuRoundSelectionState) typeof(AuRoundSystem)
            .GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_round)!;
        var planet = new RMCPlanetMapPrototypeComponent();
        SetField(planet, nameof(planet.AllowedThreats), new List<ProtoId<ThreatPrototype>> { "CMUTestThreat" });
        SetField(planet, nameof(planet.ThirdParties), new List<ProtoId<ThirdPartyPrototype>>
        {
            "CMUTestLargeSurvivors", "CMUTestSmallSurvivors",
        });
        state.SetPlanet("CMUTestPlanet", planet);
    }

    [Test]
    public void SurvivorRosterUsesConnectedPopulationAndCappedThreatBodies()
    {
        SetConnectedPlayers(40);

        Assert.That(_round.TryLockDistressSignalThirdParties(out var survivors), Is.True);

        // 40 connected players and a 20-body template must not override the four planned threat bodies.
        Assert.That(survivors, Is.EqualTo(4));
        Assert.That(_round.VehiclePopulation, Is.EqualTo(40), "Vehicle access uses connected players, including unready players.");
        Assert.That(_round.SelectedThirdParties.Select(party => party.ID),
            Is.EqualTo(new[] { "CMUTestSmallSurvivors" }));
    }

    [Test]
    public void VehicleAccessUsesTheFirstCountUntilTheLobbyResets()
    {
        var state = new AuRoundSelectionState();
        state.LockVehiclePopulation(79);
        state.LockVehiclePopulation(120);
        Assert.That(state.VehiclePopulation, Is.EqualTo(79));
        state.ResetDistressSignalThirdPartyLock();
        Assert.That(state.VehiclePopulation, Is.Null);
        state.LockVehiclePopulation(100);
        Assert.That(state.VehiclePopulation, Is.EqualTo(100));
        state.Reset();
        Assert.That(state.VehiclePopulation, Is.Null);
    }

    [Test]
    public void RoundStartRevalidationReplacesOversizedRosterAndClearsItWithoutPlayers()
    {
        SetConnectedPlayers(100);
        Assert.That(_round.TryLockDistressSignalThirdParties(out var announced), Is.True);
        Assert.That(announced, Is.EqualTo(10));

        SetConnectedPlayers(40);
        Assert.That(_round.TryLockDistressSignalThirdParties(out var survivors, revalidate: true), Is.True);
        Assert.That(survivors, Is.EqualTo(4));
        Assert.That(_round.SelectedThirdParties.Select(party => party.ID),
            Is.EqualTo(new[] { "CMUTestSmallSurvivors" }));

        SetConnectedPlayers(0);
        Assert.That(_round.TryLockDistressSignalThirdParties(out survivors, revalidate: true), Is.True);
        Assert.That(survivors, Is.Zero);
        Assert.That(_round.SelectedThirdParties, Is.Empty);
    }

    [Test]
    public void RoundStartRevalidationFillsEmptyRosterButPreservesAGroupThatStillFits()
    {
        SetConnectedPlayers(0);
        Assert.That(_round.TryLockDistressSignalThirdParties(out var survivors), Is.True);
        Assert.That(survivors, Is.Zero);

        SetConnectedPlayers(40);
        Assert.That(_round.TryLockDistressSignalThirdParties(out survivors, revalidate: true), Is.True);
        Assert.That(survivors, Is.EqualTo(4));
        var announcedParty = _round.SelectedThirdParties.Single();

        SetConnectedPlayers(100);
        Assert.That(_round.TryLockDistressSignalThirdParties(out survivors, revalidate: true), Is.True);
        Assert.That(survivors, Is.EqualTo(4));
        Assert.That(_round.SelectedThirdParties.Single(), Is.SameAs(announcedParty));
    }

    // CMU14: the survivor roster goes by everyone connected; readying up changes nothing
    private void SetConnectedPlayers(int count)
    {
        _connected = count;
    }

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .SetValue(target, value);
}
