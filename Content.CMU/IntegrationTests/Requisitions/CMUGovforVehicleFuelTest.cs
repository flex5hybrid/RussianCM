using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Requisitions;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared.CMU14.util;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Requisitions;

public sealed class CMUGovforVehicleFuelTest : GameTest
{
    private static readonly ProtoId<PlatoonPrototype> USCM = "USCM";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task FuelRemainsOrderableAfterPlatoonSelection()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var govfor = SSpawnAtPosition("CMASRSConsoleGovfor", map.GridCoords);
            var opfor = SSpawnAtPosition("CMASRSConsoleOpfor", map.GridCoords);
            var platoons = Server.System<PlatoonSpawnRuleSystem>();

            void CheckFuel()
            {
                var computer = SComp<RequisitionsComputerComponent>(govfor);
                var orders = computer.Categories.SelectMany(category => category.Entries);
                Assert.That(orders.Single(entry => entry.Crate.Id == "AU14CrateBoxFusionCells").Cost, Is.EqualTo(400));
                Assert.That(orders.Single(entry => entry.Crate.Id == "RMCFuelCan").Cost, Is.EqualTo(150));
                Assert.That(orders.Single(entry => entry.Crate.Id == "WeldingFuelTankFull").Cost, Is.EqualTo(2500));
                Assert.That(SComp<RequisitionsComputerComponent>(opfor).Categories
                    .SelectMany(category => category.Entries).Any(entry => entry.Crate.Id == "RMCFuelCan"), Is.False);
            }

            CheckFuel();
            platoons.SelectedGovforPlatoon = SProtoMan.Index(USCM);
            CheckFuel();
            Server.System<RequisitionsSystem>().ReapplyPlatoonCatalogs();
            CheckFuel();

            var elevator = SSpawnAtPosition("CMCargoElevatorGovfor", map.GridCoords);
            var computer = SComp<RequisitionsComputerComponent>(govfor);
            var account = SComp<RequisitionsAccountComponent>(computer.Account!.Value);
            var lines = new List<RequisitionsCheckoutLine>
            {
                new("RMCGeneratorFusionCell", 2),
                new("RMCFuelCan", 1),
            };
            var cost = lines.Sum(line => computer.ItemCatalog.Single(item => item.Prototype == line.Prototype).Cost * line.Amount);
            Server.System<RequisitionsSystem>().ChangeBudget(cost, "govfor");
            var balance = account.Balance;
            SEntMan.EventBus.RaiseLocalEvent(govfor, new RequisitionsCheckoutMsg(1, lines)
            {
                Actor = SEntMan.SpawnAtPosition(null, map.GridCoords),
                UiKey = RequisitionsUIKey.Key,
            });
            Assert.That(account.Balance, Is.EqualTo(balance - cost));
            Assert.That(SComp<RequisitionsElevatorComponent>(elevator).Orders.SelectMany(order => order.Entities),
                Is.EquivalentTo(lines.SelectMany(line => Enumerable.Repeat(line.Prototype, line.Amount))));
        });
    }
}
