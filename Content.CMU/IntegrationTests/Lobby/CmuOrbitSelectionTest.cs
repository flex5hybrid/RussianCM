using Content.Client.GameTicking.Managers;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;
using Robust.Shared.ContentPack;
using Content.Client.CMU14.Lobby;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CmuOrbitSelectionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Fresh = true, Destructive = true };

    [Test]
    public async Task PublishedSurveyFloorsHaveValidLandmarksAndReturnLinks()
    {
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceManager>();
            var charts = Client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<CmuLobbySurveyPrototype>();
            Assert.That(charts, Is.Not.Empty);
            var links = 0;
            foreach (var chart in charts)
            {
                var floors = new Dictionary<int, List<CmuSurveySite>> { [0] = chart.Sites };
                Assert.That(resources.ContentFileExists(chart.Texture), Is.True, chart.Texture);
                foreach (var level in chart.Levels)
                {
                    Assert.That(floors.TryAdd(level.Z, level.Sites), Is.True, chart.ID + " / duplicate Z" + level.Z);
                    Assert.That(resources.ContentFileExists(level.Texture), Is.True, level.Texture);
                }

                foreach (var (z, sites) in floors)
                {
                    foreach (var site in sites)
                    {
                        var id = $"{chart.ID} / Z{z} / {site.Name}";
                        Assert.That(site.Name, Is.Not.Empty, id);
                        Assert.That(CmuSurveyCamera.Inside(site.Position), Is.True, id);
                        Assert.That(site.Kind == CmuSurveyKind.Landing, Is.EqualTo(site.Landing), id);
                        Assert.That(site.Kind == CmuSurveyKind.Transit, Is.EqualTo(site.TargetZ.HasValue), id);
                        if (site.TargetZ is not { } destination)
                            continue;
                        Assert.That(Math.Abs(destination - z), Is.EqualTo(1), id);
                        Assert.That(floors.ContainsKey(destination), Is.True, id);
                        Assert.That(floors[destination].Exists(other =>
                            other.TargetZ == z && other.Position == site.Position), Is.True, id);
                        links++;
                    }
                }
                if (chart.Govfor is { } gov)
                    Assert.That(CmuSurveyCamera.Inside(gov), Is.True, chart.ID);
                if (chart.Opfor is { } op)
                    Assert.That(CmuSurveyCamera.Inside(op), Is.True, chart.ID);
            }
            Assert.That(links, Is.Positive, "The atlas should contain usable stairs.");
        });
    }

    [Test]
    public async Task OrbitFollowsServerSelectionsAndDropsPrivateOrObsoleteData()
    {
        var console = Server.ResolveDependency<IConsoleHost>();
        var round = Server.System<AuRoundSystem>();
        var ticker = Client.System<ClientGameTicker>();
        LobbyOrbitInfo? published = null;

        void OnInfoChanged() => published = ticker.LobbyOrbit;

        async Task CheckChange(Action select, Action<LobbyOrbitInfo> check)
        {
            await Client.WaitPost(() => published = null);
            await Server.WaitPost(select);
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() =>
            {
                // Consumers of InfoBlobUpdated must already see the new snapshot.
                Assert.That(published, Is.SameAs(ticker.LobbyOrbit));
                check(ticker.LobbyOrbit);
            });
        }

        await Client.WaitPost(() => ticker.InfoBlobUpdated += OnInfoChanged);
        try
        {
            await CheckChange(() =>
            {
                Server.System<GameTicker>().PauseStart();
                console.ExecuteCommand("setgamepreset ForceOnForce 1");
                console.ExecuteCommand("setplanet CMUPlanetStableGarrisonRedux");
                round.SetGovforShip(string.Empty);
                round.SetOpforShip(string.Empty);
                console.ExecuteCommand("setgovfor USCM");
                console.ExecuteCommand("setopfor UPP");
            }, orbit =>
            {
                Assert.That(orbit.PlanetId, Is.EqualTo("CMUPlanetStableGarrisonRedux"));
                Assert.That(orbit.MapId, Is.EqualTo("StableGarrisonRedux"));
                Assert.That(orbit.Govfor.PlatoonId, Is.EqualTo("USCM"));
                Assert.That(orbit.Govfor.PlatoonName, Is.Not.Null.And.Not.Empty);
                Assert.That(orbit.Govfor.InShip, Is.False);
                Assert.That(orbit.Opfor.PlatoonId, Is.EqualTo("UPP"));
                Assert.That(orbit.Opfor.InShip, Is.True);
                Assert.That(orbit.Opfor.ShipId, Is.Null, "A potential ship is not a vote result.");
                Assert.That(orbit.Opfor.ShipName, Is.Null);
            });

            await CheckChange(() => console.ExecuteCommand("setopforship USSBushRedux"), orbit =>
            {
                Assert.That(orbit.Opfor.ShipId, Is.EqualTo("USSBushRedux"));
                Assert.That(orbit.Opfor.ShipName, Is.EqualTo("USS George Bush"));
            });
            await CheckChange(() => console.ExecuteCommand("setplanet AUPlanetShepherdsPride"), orbit =>
            {
                Assert.That(orbit.PlanetId, Is.EqualTo("AUPlanetShepherdsPride"));
                Assert.That(orbit.MapId, Is.EqualTo("Sheperds"));
                Assert.That(orbit.Govfor.InShip, Is.True);
                Assert.That(orbit.Govfor.ShipId, Is.Null);
            });
            await CheckChange(() => console.ExecuteCommand("setgovforship USSBushRedux"), orbit =>
            {
                Assert.That(orbit.Govfor.ShipId, Is.EqualTo("USSBushRedux"));
                Assert.That(orbit.Opfor.ShipId, Is.EqualTo(orbit.Govfor.ShipId));
            });
            await CheckChange(() => console.ExecuteCommand("setplanet CMUPlanetStableGarrisonRedux"), orbit =>
            {
                Assert.That(orbit.Govfor.InShip, Is.False);
                Assert.That(orbit.Govfor.ShipId, Is.Null);
                Assert.That(orbit.Govfor.ShipName, Is.Null);
                Assert.That(orbit.Opfor.ShipId, Is.EqualTo("USSBushRedux"));
            });

            // BEAR is a real platoon with showInVote=false. The previous visible
            // platoon, its ship and even the spawn route must disappear together.
            await CheckChange(() => console.ExecuteCommand("setopfor BEAR"), orbit =>
                Assert.That(orbit.Opfor, Is.EqualTo(new LobbyOrbitSide())));
            await CheckChange(() => console.ExecuteCommand("setopfor UPP"), orbit =>
                Assert.That(orbit.Opfor.PlatoonId, Is.EqualTo("UPP")));
            await CheckChange(() => console.ExecuteCommand("setgamepreset DistressSignal 1"), orbit =>
            {
                Assert.That(orbit.Govfor.PlatoonId, Is.EqualTo("USCM"));
                Assert.That(orbit.Opfor, Is.EqualTo(new LobbyOrbitSide()));
            });
            await CheckChange(() => console.ExecuteCommand("setgamepreset ForceOnForce 1 ColonyFall"), orbit =>
                Assert.That(orbit, Is.EqualTo(new LobbyOrbitInfo())));
            await CheckChange(() => console.ExecuteCommand("setgamepreset ForceOnForce 1"), orbit =>
            {
                Assert.That(orbit.MapId, Is.EqualTo("StableGarrisonRedux"));
                Assert.That(orbit.Opfor.PlatoonId, Is.EqualTo("UPP"));
            });
        }
        finally
        {
            await Client.WaitPost(() => ticker.InfoBlobUpdated -= OnInfoChanged);
        }
    }
}
