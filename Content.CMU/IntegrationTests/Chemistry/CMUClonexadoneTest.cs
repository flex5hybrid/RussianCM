using Content.IntegrationTests.Fixtures;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;

namespace Content.IntegrationTests.CMU14.Chemistry;

[TestFixture]
public sealed class CMUClonexadoneTest : GameTest
{
    [Test]
    public async Task PhoronLimitedMixtureFinishesAtNetRecipeCost()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var beaker = SEntMan.SpawnAtPosition("LargeBeaker", map.GridCoords);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(beaker, "beaker", out var solution, out var mixture), Is.True);
            solutions.TryAddSolution(solution!.Value, new Solution("CMCryoxadone", 30));
            solutions.TryAddSolution(solution.Value, new Solution("RMCSodium", 30));
            solutions.TryAddSolution(solution.Value, new Solution("RMCPhoron", 2));

            Assert.That(mixture!.GetTotalPrototypeQuantity("CMClonexadone"), Is.EqualTo((FixedPoint2) 40));
            Assert.That(mixture.GetTotalPrototypeQuantity("CMCryoxadone"), Is.EqualTo((FixedPoint2) 10));
            Assert.That(mixture.GetTotalPrototypeQuantity("RMCSodium"), Is.EqualTo((FixedPoint2) 10));
            Assert.That(mixture.GetTotalPrototypeQuantity("RMCPhoron"), Is.EqualTo(FixedPoint2.Zero));
        });
    }
}
