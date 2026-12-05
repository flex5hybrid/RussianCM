using System.Linq;
using Content.Client.CMU14.Construction.CustomConstruction;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Cooking;

namespace Content.IntegrationTests.CMU14.Prototypes;

[TestFixture]
public sealed class CMUPrototypeAncestryTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: CMUAncestryTestRoot
          abstract: true
        - type: entity
          id: CMUAncestryTestLeft
          parent: CMUAncestryTestRoot
          abstract: true
        - type: entity
          id: CMUAncestryTestRight
          parent: CMUAncestryTestRoot
          abstract: true
        - type: entity
          id: CMUAncestryTestIngredient
          parent: [CMUAncestryTestLeft, CMUAncestryTestRight]
          name: test ingredient
        - type: cookingTagMap
          id: CMUAncestryTestRootTags
          entities: [CMUAncestryTestRoot]
          tags: [RUMCCookMeat]
        - type: cookingTagMap
          id: CMUAncestryTestRightTags
          entities: [CMUAncestryTestRight]
          tags: [RUMCCookMeatSlice]
        - type: cookingTagMap
          id: CMUAncestryTestIngredientTags
          entities: [CMUAncestryTestIngredient]
          tags: [RUMCCookCheese]
        """;

    [Test]
    public async Task IngredientTagsAndPickerCountsIncludeEachAbstractAncestorOnce()
    {
        const string ingredient = "CMUAncestryTestIngredient";
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var uid = SEntMan.SpawnAtPosition(ingredient, map.GridCoords);
            var tags = Server.System<SharedCookingSystem>().GetTags(uid).Select(tag => tag.Id);
            Assert.That(tags, Is.EquivalentTo(new[] { "RUMCCookMeat", "RUMCCookMeatSlice", "RUMCCookCheese" }));
        });

        await Client.WaitAssertion(() =>
        {
            var index = EntityParentIndex.Build(CProtoMan);
            foreach (var parent in new[] { "CMUAncestryTestLeft", "CMUAncestryTestRight", "CMUAncestryTestRoot" })
            {
                Assert.That(index.HasAncestor(ingredient, parent), Is.True, parent);
                Assert.That(index.ParentCounts[parent], Is.EqualTo(1), parent);
            }
            Assert.That(index.HasAncestor(ingredient, ingredient), Is.False);
        });
    }
}
