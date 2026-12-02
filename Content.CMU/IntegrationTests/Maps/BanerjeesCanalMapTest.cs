using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Dropship;
using Content.Shared.CMU14.Threats;
using Content.Shared.Maps;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.Maps;

/// <summary>Banerjee's Canal (RMC-14 #9767) must load and carry what Distress Signal needs to spawn its threats.</summary>
[TestFixture]
public sealed class BanerjeesCanalMapTest : GameTest
{
    private static readonly ProtoId<GamePresetPrototype> DistressSignal = "DistressSignal";
    private static readonly ProtoId<GameMapPrototype> GameMap = "banerjeescanal";

    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task LoadsWithDistressSignalMarkers()
    {
        await Server.WaitAssertion(() =>
        {
            var preset = SProtoMan.Index(DistressSignal);
            Assert.That(preset.SupportedPlanets, Does.Contain("CMUPlanetBanerjeesCanal"));

            var options = DeserializationOptions.Default with { InitializeMaps = true, PauseMaps = true };
            var loader = Server.System<MapLoaderSystem>();
            var gameMap = SProtoMan.Index(GameMap);
            Assert.That(gameMap.MapsBelow, Has.Count.EqualTo(1));
            Assert.That(gameMap.MapsAbove, Has.Count.EqualTo(3));
            foreach (var level in gameMap.MapsBelow.Concat(gameMap.MapsAbove))
            {
                Assert.That(loader.TryLoadMap(level, out _, out _, options), Is.True, $"{level} must load.");
            }

            Assert.That(loader.TryLoadMap(gameMap.MapPath, out var map, out _, options), Is.True);
            var mapId = SEntMan.GetComponent<MapComponent>(map!.Value.Owner).MapId;

            // The loaded map stays paused, so queries must include paused entities.
            var markers = new List<ThreatSpawnMarkerComponent>();
            var markerQuery = SEntMan.AllEntityQueryEnumerator<ThreatSpawnMarkerComponent, TransformComponent>();
            while (markerQuery.MoveNext(out var marker, out var xform))
            {
                if (xform.MapID == mapId)
                    markers.Add(marker);
            }

            var threat = markers.Where(m => !m.ThirdParty).ToList();
            var destinations = 0;
            var destinationQuery = SEntMan.AllEntityQueryEnumerator<DropshipDestinationComponent, TransformComponent>();
            while (destinationQuery.MoveNext(out _, out var xform))
            {
                if (xform.MapID == mapId)
                    destinations++;
            }

            Assert.Multiple(() =>
            {
                Assert.That(threat.Count(m => m.ThreatMarkerType == ThreatMarkerType.Leader), Is.GreaterThanOrEqualTo(1));
                // One body per marker; covers the xeno larva scaling at high population.
                Assert.That(threat.Count(m => m.ThreatMarkerType == ThreatMarkerType.Member), Is.GreaterThanOrEqualTo(25));
                Assert.That(markers.Count(m => m.ThirdParty && m.ThreatMarkerType == ThreatMarkerType.Leader), Is.GreaterThanOrEqualTo(2));
                Assert.That(markers.Count(m => m.ThirdParty && m.ThreatMarkerType == ThreatMarkerType.Member), Is.GreaterThanOrEqualTo(20));
                Assert.That(destinations, Is.GreaterThanOrEqualTo(4), "Two primary LZs and two improvised third-party LZs.");
            });
        });
    }
}
