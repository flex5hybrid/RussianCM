using Content.IntegrationTests.Fixtures;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Damage;

public sealed class HouseholdImpactTest : GameTest
{
    [TestCase("ForkPlastic")]
    [TestCase("SpoonPlastic")]
    [TestCase("KnifePlastic")]
    [TestCase("RMCForkPlastic")]
    [TestCase("CMUMRESpork")]
    [TestCase("RMCRollingPin")]
    [TestCase("CMUCanOpener")]
    public async Task HouseholdItemsCannotDamageWalls(string prototype)
    {
        await Server.WaitAssertion(() =>
        {
            var wall = SEntMan.Spawn("WallSolid");
            var item = SEntMan.Spawn(prototype);

            try
            {
                var system = SEntMan.System<DamageableSystem>();
                var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 5, ["Structural"] = 30 } };

                foreach (var delivery in new[] { DamageImpactDelivery.Melee, DamageImpactDelivery.Thrown })
                {
                    var impact = DamageImpact.MeleeSlash with { Delivery = delivery };
                    system.TryChangeDamage(wall, damage, ignoreResistances: true, tool: item, impact: impact);
                }

                Assert.That(system.GetTotalDamage(wall), Is.EqualTo(FixedPoint2.Zero));
            }
            finally
            {
                SEntMan.DeleteEntity(item);
                SEntMan.DeleteEntity(wall);
            }
        });
    }

    [Test]
    public async Task HouseholdItemsHurtMobsAndConstructionToolsDamageWalls()
    {
        await Server.WaitAssertion(() =>
        {
            var wall = SEntMan.Spawn("WallSolid");
            var mob = SEntMan.Spawn("RuMCBiologicalDamageTestTarget");
            var fork = SEntMan.Spawn("RMCForkPlastic");
            var tool = SEntMan.Spawn("JawsOfLife");

            try
            {
                var system = SEntMan.System<DamageableSystem>();
                var blunt = new DamageSpecifier { DamageDict = { ["Blunt"] = 1 } };
                var structural = new DamageSpecifier { DamageDict = { ["Structural"] = 30 } };
                system.TryChangeDamage(mob, blunt, ignoreResistances: true, tool: fork, impact: DamageImpact.MeleeSlash);
                system.TryChangeDamage(wall, structural, ignoreResistances: true, tool: tool, impact: DamageImpact.MeleeSlash);

                Assert.That(system.GetTotalDamage(mob), Is.GreaterThan(FixedPoint2.Zero));
                Assert.That(system.GetTotalDamage(wall), Is.GreaterThan(FixedPoint2.Zero));
            }
            finally
            {
                SEntMan.DeleteEntity(tool);
                SEntMan.DeleteEntity(fork);
                SEntMan.DeleteEntity(mob);
                SEntMan.DeleteEntity(wall);
            }
        });
    }

    [TestPrototypes]
    private const string TargetPrototype = """
- type: entity
  id: RuMCBiologicalDamageTestTarget
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
""";
}
