using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;

namespace Content.IntegrationTests.CMU.Requisitions;

public sealed class CMUMilitaryHazardGearTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task OnlyCivilianLiftsSupplyTheT20()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var colony = SSpawnAtPosition("CMASRSConsoleColony", map.GridCoords);
            var govfor = SSpawnAtPosition("CMASRSConsoleGovfor", map.GridCoords);
            var opfor = SSpawnAtPosition("CMASRSConsoleOpfor", map.GridCoords);

            void CheckCatalog(EntityUid console, bool military)
            {
                var computer = SComp<RequisitionsComputerComponent>(console);
                var crates = computer.Categories.SelectMany(category => category.Entries).Select(entry => entry.Crate.Id);
                var items = computer.ItemCatalog.Select(item => item.Prototype.Id);
                Assert.That(crates, Does.Contain(military ? "CMUCrateHazardGearMilitary" : "CMUCrateHazardGear"));
                Assert.That(crates, Does.Not.Contain(military ? "CMUCrateHazardGear" : "CMUCrateHazardGearMilitary"));
                Assert.That(items.Contains("CMUArmorFirefighterUPP"), Is.EqualTo(!military));
            }

            void CheckLifts()
            {
                CheckCatalog(govfor, true);
                CheckCatalog(opfor, true);
                CheckCatalog(colony, false);
            }

            CheckLifts();
            Server.System<RequisitionsSystem>().ReapplyPlatoonCatalogs();
            CheckLifts();
        });
    }
}
