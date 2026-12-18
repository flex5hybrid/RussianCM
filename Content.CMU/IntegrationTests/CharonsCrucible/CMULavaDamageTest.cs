using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// Standing in lava burns everyone: a heat suit, fire immunity or a heat-proof body only keep the flames off,
/// not the lava's own heat damage.
/// </summary>
[TestFixture]
public sealed class CMULavaDamageTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestCase(null, null)]
    [TestCase("CMUSuitProximityHZP12", null)] // heat suit: lava protection, fire tile immunity, ignition immunity
    [TestCase(null, "HellSpawn")] // a body that takes no Heat at all
    public async Task LavaBurnsThroughHeatProtection(string? suit, string? modifierSet)
    {
        var map = await Pair.CreateTestMap();
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            var lava = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMUFloorCharonsCrucibleHotLava"].TileId);
            Server.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, lava);

            mob = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            if (suit != null)
            {
                var item = SEntMan.SpawnEntity(suit, map.GridCoords);
                Assert.That(Server.System<InventorySystem>().TryEquip(mob, item, "outerClothing", silent: true, force: true));
            }

            if (modifierSet != null)
                Server.System<DamageableSystem>().SetDamageModifierSetId(mob, modifierSet);
        });

        await Pair.RunSeconds(3.5f);

        await Server.WaitAssertion(() =>
        {
            var heat = Server.System<DamageableSystem>().GetAllDamage(mob).DamageDict.GetValueOrDefault("Heat");
            Assert.That(heat, Is.GreaterThanOrEqualTo(FixedPoint2.New(10)), "lava's heat damage ignores protection");
        });
    }
}
