using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Access.Components;
using Content.Shared.CMU14;
using Content.Shared.CMU14.util;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Construction;

public sealed class CMUCommanderEquipmentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId PlatoonSpawn = "PlatoonSpawn";

    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: CMUCommanderEquipmentTestPlanet
          components:
          - type: RMCPlanetMapPrototype
            mapId: USSBushRedux
            defaultgovfor: USCM
            defaultopfor: UPP
            govforinship: true
            opforinship: true
            govfordropships: 0
            opfordropships: 0
        """;

    [TestCase("DistressSignal", "govfor", "USCM", "CMUBattalionCommanderCombatVendorDistressFOF", "AU14AccessGovforCommand")]
    [TestCase("ForceOnForce", "opfor", "UPP", "CMUBattalionCommanderCombatVendorDistressFOF", "AU14AccessOpforCommand")]
    [TestCase("Insurgency", "govfor", "USCM", "CMUBattalionCommanderCombatVendorInsurgency", "AU14AccessGovforCommand")]
    [TestCase("Insurgency", "govfor", "WEYU", "CMUWYPMCBattalionCommanderCombatVendor", "AU14AccessGovforCommand")]
    public async Task ShipMarkersPreferFactionVendorsAndKitContainsOnlyGear(
        string preset, string faction, string platoon, string weaponVendor, string access)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var ticker = Server.System<GameTicker>();
            typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!
                .SetValue(ticker, SProtoMan.Index<GamePresetPrototype>(preset));
            Assert.That(Server.System<AuRoundSystem>().SetPlanet("CMUCommanderEquipmentTestPlanet"), Is.True);
            var spawnRule = Server.System<PlatoonSpawnRuleSystem>();
            var selectedPlatoon = SProtoMan.Index<PlatoonPrototype>(platoon);
            if (faction == "opfor")
                spawnRule.SelectedOpforPlatoon = selectedPlatoon;
            else
                spawnRule.SelectedGovforPlatoon = selectedPlatoon;

            SEntMan.EnsureComponent<ShipFactionComponent>(map.Grid).Faction = faction;

            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            maps.SetTile(map.Grid, new Vector2i(-1, 0), map.Tile.Tile);
            var clothing = map.GridCoords.Offset(new Vector2(1.5f, 0.5f));
            var weapons = map.GridCoords.Offset(new Vector2(-0.5f, 0.5f));
            SEntMan.SpawnAttachedTo("CMUVMarkerCommanderClothing", clothing);
            SEntMan.SpawnAttachedTo("CMUVMarkerCommanderWeapons", weapons);
            Assert.That(ticker.StartGameRule(PlatoonSpawn), Is.True);

            var vendors = SEntMan.EntityQuery<CMAutomatedVendorComponent, TransformComponent>()
                .Where(pair => pair.Item2.GridUid == map.Grid.Owner)
                .ToArray();
            Assert.That(vendors.Select(pair => PrototypeId(pair.Item2.Owner)),
                Is.EquivalentTo(new[] { "CMUBattalionCommanderVendor", weaponVendor }));
            foreach (var (vendor, transform) in vendors)
            {
                Assert.That(transform.Anchored, Is.True);
                Assert.That(vendor.Faction, Is.EqualTo(faction));
                var reader = SComp<AccessReaderComponent>(transform.Owner);
                Assert.That(reader.AccessLists.SelectMany(group => group).Select(id => id.Id),
                    Is.EquivalentTo(new[] { access }));
            }

            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var kit = SEntMan.SpawnAttachedTo("CMUKitPlatoonCommander", center);
            var contents = SComp<StorageComponent>(kit).Container.ContainedEntities;
            Assert.That(contents, Has.Count.EqualTo(7));
            Assert.That(contents.Select(PrototypeId), Does.Not.Contain("CMUCommanderOverwatchConsoleDeployer"));
        });
    }

    private string? PrototypeId(EntityUid item) => SComp<MetaDataComponent>(item).EntityPrototype?.ID;
}
