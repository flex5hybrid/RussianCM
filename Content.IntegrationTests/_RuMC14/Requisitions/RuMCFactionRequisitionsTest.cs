#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._RuMC14.Requisitions;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Vendors;
using Content.Shared._RuMC14.Requisitions;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Requisitions;

[TestOf(typeof(RuMCFactionRequisitionsSystem))]
public sealed class RuMCFactionRequisitionsTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: RuMCTestRequisitionsItemA

- type: entity
  id: RuMCTestRequisitionsItemB

- type: entity
  id: RuMCTestRequisitionsItemC

- type: entity
  id: RuMCTestRequisitionsVendorA
  components:
  - type: RuMCFactionRequisitions
    exclude:
    - RuMCTestRequisitionsItemA
    entries:
      RuMCTestRequisitionsItemB:
        cost: 100

- type: entity
  id: RuMCTestRequisitionsVendorB
  components:
  - type: RuMCFactionRequisitions
    entries:
      RuMCTestRequisitionsItemB:
        cost: 1500
        maxStock: 2
      RuMCTestRequisitionsItemC:
        roundLimit: 1
";

    private static readonly EntProtoId VendorA = "RuMCTestRequisitionsVendorA";
    private static readonly EntProtoId VendorB = "RuMCTestRequisitionsVendorB";

    [SidedDependency(Side.Server)] private readonly RuMCFactionRequisitionsSystem _system = null!;
    [SidedDependency(Side.Server)] private readonly IComponentFactory _factory = null!;

    [Test]
    [RunOnSide(Side.Server)]
    public void ExcludesItemsAndOverridesOnlySetFields()
    {
        var a = new RequisitionsEntry { Crate = "RuMCTestRequisitionsItemA", Cost = 100 };
        var b = new RequisitionsEntry { Crate = "RuMCTestRequisitionsItemB", Cost = 600 };
        var c = new RequisitionsEntry { Crate = "RuMCTestRequisitionsItemC", Cost = 250 };
        var defaults = new RequisitionsEntry { Crate = "RuMCTestRequisitionsItemC", Cost = 250 };
        var orders = new List<RequisitionsEntry> { a, b, c };
        _system.Apply(orders, new[] { SProtoMan.Index(VendorA), SProtoMan.Index(VendorB) });

        Assert.Multiple(() =>
        {
            Assert.That(orders, Is.EqualTo(new[] { b, c }));

            // The first vendor wins
            Assert.That(b.Cost, Is.EqualTo(100));
            Assert.That(b.MaxStock, Is.EqualTo(defaults.MaxStock));

            Assert.That(c.RoundLimit, Is.EqualTo(1));
            Assert.That(c.Cost, Is.EqualTo(250));
            Assert.That(c.MaxStock, Is.EqualTo(defaults.MaxStock));
            Assert.That(c.StartingStock, Is.EqualTo(defaults.StartingStock));
            Assert.That(c.StockReplenishDelay, Is.EqualTo(defaults.StockReplenishDelay));
            Assert.That(c.StockReplenishAmount, Is.EqualTo(defaults.StockReplenishAmount));
        });
    }

    /// <summary>
    ///     Every configured item must be sold by its vendor and cost more than 0.
    /// </summary>
    [Test]
    [RunOnSide(Side.Server)]
    public void ConfiguredItemsAreSoldByVendor()
    {
        using var scope = Assert.EnterMultipleScope();

        foreach (var proto in SProtoMan.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract ||
                Pair.IsTestEntityPrototype(proto.ID) ||
                !proto.TryComp(out RuMCFactionRequisitionsComponent? settings, _factory))
                continue;

            var sold = new HashSet<EntProtoId>();
            if (proto.TryComp(out CMAutomatedVendorComponent? vendor, _factory))
            {
                foreach (var section in vendor.Sections)
                foreach (var entry in section.Entries)
                {
                    sold.Add(entry.Id);
                }
            }

            foreach (var id in settings.Exclude)
            {
                Assert.That(sold, Does.Contain(id),
                    $"{proto.ID} excludes {id}, but does not sell it. Remove it from exclude.");
            }

            foreach (var (id, entry) in settings.Entries)
            {
                Assert.That(sold, Does.Contain(id),
                    $"{proto.ID} tunes {id}, but does not sell it. Remove it from entries.");
                Assert.That(entry.Cost is null or > 0,
                    $"{proto.ID} sets {id} cost to {entry.Cost}. Cost must be above 0.");
                Assert.That(settings.Exclude, Does.Not.Contain(id),
                    $"{proto.ID} both excludes and tunes {id}. Keep only one.");
            }
        }
    }
}
