using Content.Client.Verbs;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.CMU14.Dropship;

public sealed class CMUCasContextMenuTest : InteractionTest
{
    protected override string PlayerPrototype => "CMMobHuman";

    [TestPrototypes]
    private const string RepeatedBreach = """
        - type: entity
          id: CMUTestRepeatedBreach
          components:
          - type: ActivateDropshipWeaponOnSpawn
          - type: DropshipAmmo
            weapon: CMUDropshipAttachmentJDAMBombClamp
            rounds: 2
            maxRounds: 2
            roundsPerShot: 2
            shotsPerVolley: 1
            bulletSpread: 0
            breachRadius: 1
            travelTime: 0
        """;

    [Test]
    public async Task RepeatedHitsAtOneBreachShowOneFootprintPerDeck()
    {
        EntityUid roof = default;
        MapId roofMap = default;
        var decks = Server.System<CMUZLevelsSystem>();
        await Server.WaitPost(() =>
        {
            roof = Server.System<SharedMapSystem>().CreateMap(out roofMap);
            Assert.That(decks.TryAddMapsIntoZNetwork(decks.CreateZNetwork(),
                new() { [MapData.MapUid] = 0, [roof] = 1 }), Is.True);
            SEntMan.SpawnEntity("CMUTestRepeatedBreach", ToServer(PlayerCoords));
        });
        try
        {
            await RunTicks(3);
            await Server.WaitAssertion(() =>
            {
                var visibleOn = new List<MapId>();
                var query = SEntMan.EntityQueryEnumerator<CMUCasFootprintComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out var footprint, out var xform))
                {
                    if (xform.MapID != MapId && xform.MapID != roofMap)
                        continue;
                    visibleOn.Add(xform.MapID);
                    Assert.That(footprint.TileRadius, Is.EqualTo(1));
                    Assert.That(SEntMan.HasComponent<CMUCasVisualEffectComponent>(uid), Is.True);
                }
                Assert.That(visibleOn, Is.EquivalentTo(new[] { MapId, roofMap }));
            });
        }
        finally
        {
            await Server.WaitPost(() => SEntMan.DeleteEntity(roof));
        }
    }

    [Test]
    public async Task RightClickShowsItemsThroughTheBreachEffects()
    {
        NetEntity crate = default;
        NetEntity[] effects = new NetEntity[3];
        await Server.WaitPost(() =>
        {
            var pos = ToServer(PlayerCoords);
            crate = SEntMan.GetNetEntity(SEntMan.SpawnEntity("CrateGenericSteel", pos));
            string[] prototypes = ["CMUBreachDaylight", "RMCDropshipZLevelBreach", "CMUCasEffectAnchor"];
            for (var i = 0; i < prototypes.Length; i++)
            {
                var effect = SEntMan.SpawnEntity(prototypes[i], pos);
                if (SEntMan.TryGetComponent<TimedDespawnComponent>(effect, out var despawn))
                    despawn.Lifetime = 60;
                effects[i] = SEntMan.GetNetEntity(effect);
            }
        });
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var verbs = Client.System<VerbSystem>();
            var previous = verbs.Visibility;
            try
            {
                var position = Client.System<SharedTransformSystem>().ToMapCoordinates(ToClient(PlayerCoords));
                foreach (var visibility in new[] { MenuVisibility.Default, MenuVisibility.All })
                {
                    verbs.Visibility = visibility;
                    Assert.That(verbs.TryGetEntityMenuEntities(position, out var entries), Is.True);
                    Assert.That(entries, Does.Contain(ToClient(crate)));
                    foreach (var effect in effects)
                    {
                        Assert.That(CEntMan.TryGetEntity(effect, out var visual), Is.True);
                        Assert.That(entries, Does.Not.Contain(visual));
                    }
                }
            }
            finally
            {
                verbs.Visibility = previous;
            }
        });
    }
}
