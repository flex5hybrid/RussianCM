using Content.IntegrationTests.Fixtures;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Nutrition;

public sealed class CMUMealPacingTest : GameTest
{
    [Test]
    public async Task ForkAllowsOneTimedBiteAndStopsRepeatingWhenFull()
    {
        var map = await Pair.CreateTestMap();
        EntityUid marine = default, meal = default, second = default;
        var biteTicks = 0;

        await Server.WaitAssertion(() =>
        {
            marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Server.System<SharedGodmodeSystem>().EnableGodmode(marine);
            var hunger = Server.System<SatiationSystem>();
            hunger.SetValue((marine, SComp<SatiationComponent>(marine)), SatiationSystem.Hunger, 390f);
            var fork = SSpawnAtPosition("RMCFork", map.GridCoords);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(marine, fork), Is.True);
            meal = SSpawnAtPosition("CMUMREFoodUSCMMeatSpaghetti", map.GridCoords);
            second = SSpawnAtPosition("CMUMREFoodUSCMMeatSpaghetti", map.GridCoords);
            var ingestion = Server.System<IngestionSystem>();
            var utensil = (fork, SComp<UtensilComponent>(fork));
            Assert.That(ingestion.TryUseUtensil(marine, meal, utensil), Is.True);
            Assert.That(ingestion.TryUseUtensil(marine, second, utensil), Is.False);
            Assert.That(ingestion.EdibleVolume((meal, SComp<EdibleComponent>(meal))).Int(), Is.EqualTo(20));
            var seconds = SComp<EdibleComponent>(meal).Delay.TotalSeconds * IngestionSystem.CMUIngestionDelayMultiplier;
            biteTicks = (int) Math.Ceiling(seconds * Server.ResolveDependency<IGameTiming>().TickRate) + 3;
        });

        await Pair.RunTicksSync(biteTicks);
        await Server.WaitAssertion(() =>
        {
            var ingestion = Server.System<IngestionSystem>();
            Assert.That(ingestion.EdibleVolume((meal, SComp<EdibleComponent>(meal))).Int(), Is.EqualTo(17));
            Server.System<SatiationSystem>().SetValue((marine, SComp<SatiationComponent>(marine)), SatiationSystem.Hunger, 420f);
            Assert.That(ingestion.TryIngest(marine, second), Is.False);
        });

        await Pair.RunTicksSync(biteTicks);
        await Server.WaitAssertion(() =>
        {
            var ingestion = Server.System<IngestionSystem>();
            Assert.That(ingestion.EdibleVolume((meal, SComp<EdibleComponent>(meal))).Int(), Is.EqualTo(17));
            Assert.That(ingestion.EdibleVolume((second, SComp<EdibleComponent>(second))).Int(), Is.EqualTo(20));
        });
    }
}
