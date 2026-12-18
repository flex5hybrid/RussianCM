using Content.IntegrationTests.Fixtures;
using Content.Shared.Antag;
using Content.Shared.Chemistry.Components;
using Content.Shared.CMU14.Round.Antags.Cannibal;
using Content.Shared.CMU14.Traits.Conditions;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Nutrition;

[TestFixture]
public sealed class CMUCannibalMealTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task CannibalDigestsHumanMeatAndGetsHungrySooner()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var eater = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var feeder = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var satiation = SEntMan.GetComponent<SatiationComponent>(eater);
            var hunger = satiation.GetOrNull(SatiationSystem.Hunger)!;
            var thirst = satiation.GetOrNull(SatiationSystem.Thirst)!;
            var normalHunger = hunger.ActualChangeRate;
            var normalThirst = thirst.ActualChangeRate;

            SEntMan.AddComponents(eater, SProtoMan.Index<AntagSpecifierPrototype>("Cannibal").Components);
            Assert.That(normalHunger, Is.Negative);
            Assert.That(hunger.ActualChangeRate, Is.EqualTo(normalHunger * 1.5f).Within(0.00001f));
            Assert.That(thirst.ActualChangeRate, Is.EqualTo(normalThirst));

            var raw = SEntMan.SpawnEntity("FoodMeatHuman", map.GridCoords);
            var cutlet = SEntMan.SpawnEntity("CMUHumanMeatCutlet", map.GridCoords);
            var animal = SEntMan.SpawnEntity("FoodMeat", map.GridCoords);
            var steak = SEntMan.SpawnEntity("CMUHumanSteak", map.GridCoords);
            void CheckBite(EntityUid target, EntityUid food, bool digested)
            {
                var bite = new Solution();
                bite.AddReagent("UncookedAnimalProteins", 4);
                bite.AddReagent("Toxin", 1);
                var ev = new IngestingEvent(food, bite, target == eater);
                SEntMan.EventBus.RaiseLocalEvent(target, ref ev);
                Assert.That(bite.GetTotalPrototypeQuantity("UncookedAnimalProteins").Float(), Is.EqualTo(digested ? 0f : 4f));
                Assert.That(bite.GetTotalPrototypeQuantity("Protein").Float(), Is.EqualTo(digested ? 4f : 0f));
                Assert.That(bite.GetTotalPrototypeQuantity("Toxin").Float(), Is.EqualTo(1f));
            }

            CheckBite(eater, raw, true);
            CheckBite(eater, cutlet, true);
            CheckBite(eater, animal, false);
            CheckBite(feeder, raw, false);

            var damage = SEntMan.System<DamageableSystem>();
            var wound = new DamageSpecifier();
            wound.DamageDict["Blunt"] = 10;
            damage.TryChangeDamage(eater, wound, true);
            var cannibal = SEntMan.GetComponent<CannibalComponent>(eater);
            Assert.That(cannibal.MealsEaten, Is.Zero);
            foreach (var food in new[] { raw, steak })
            {
                var before = damage.GetAllDamage(eater).GetTotal();
                var finished = new FullyEatenEvent(feeder) { Eater = eater };
                SEntMan.EventBus.RaiseLocalEvent(food, ref finished);
                Assert.That(damage.GetAllDamage(eater).GetTotal(), Is.LessThan(before));
            }
            Assert.That(cannibal.MealsEaten, Is.EqualTo(2));

            SEntMan.RemoveComponent<CMUHeartyAppetiteComponent>(eater);
            Assert.That(hunger.ActualChangeRate, Is.EqualTo(normalHunger).Within(0.00001f));
        });
    }
}
