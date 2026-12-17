using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Requisitions;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared.CMU14.util;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Requisitions;

public sealed class CMUGovforStockTest : GameTest
{
    private static readonly ProtoId<PlatoonPrototype> USCM = "USCM";

    // These checks replace both sides' platoon selections and mutate the faction accounts.
    public override PoolSettings PoolSettings => new() { Connected = true, Destructive = true };

    private RequisitionsBuiState State(EntityUid console)
    {
        Assert.That(Server.System<UserInterfaceSystem>()
            .TryGetUiState<RequisitionsBuiState>(console, RequisitionsUIKey.Key, out var state), Is.True);
        return state!;
    }

    private RequisitionsItemStockInfo Item(EntityUid console, string id) =>
        State(console).ItemStock.Single(item => item.Prototype.Id == id);

    [Test]
    public async Task CratesAndIndividualItemsShareOneAllowance()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var platoons = Server.System<PlatoonSpawnRuleSystem>();
            platoons.SelectedGovforPlatoon = platoons.SelectedOpforPlatoon = SProtoMan.Index(USCM);
            var first = SSpawnAtPosition("CMASRSConsoleGovfor", map.GridCoords);
            var other = SSpawnAtPosition("CMASRSConsoleGovfor", map.GridCoords);
            var enemy = SSpawnAtPosition("CMASRSConsoleOpfor", map.GridCoords);
            var elevator = SSpawnAtPosition("CMCargoElevatorGovfor", map.GridCoords);
            var orders = SComp<RequisitionsElevatorComponent>(elevator).Orders;
            var user = SEntMan.SpawnAtPosition(null, map.GridCoords);
            var computer = SComp<RequisitionsComputerComponent>(first);
            var account = SComp<RequisitionsAccountComponent>(computer.Account!.Value);
            var system = Server.System<RequisitionsSystem>();
            system.ChangeBudget(0, "govfor");

            var enemyAmmo = SComp<RequisitionsComputerComponent>(enemy).Categories.SelectMany(c => c.Entries)
                .Single(e => e.Crate.Id == "CMUCrateVehicleAmmoCupolaMixed");
            Assert.That(enemyAmmo.StockReplenishDelay, Is.EqualTo(TimeSpan.FromMinutes(5)));

            void Checkout(EntityUid terminal, params RequisitionsCheckoutLine[] lines)
            {
                SEntMan.EventBus.RaiseLocalEvent(terminal, new RequisitionsCheckoutMsg(1, lines.ToList())
                {
                    Actor = user,
                    UiKey = RequisitionsUIKey.Key,
                });
            }

            void Buy(string crate)
            {
                var categories = computer.Categories;
                var category = categories.FindIndex(c => c.Entries.Any(e => e.Crate.Id == crate));
                var index = categories[category].Entries.FindIndex(e => e.Crate.Id == crate);
                SEntMan.EventBus.RaiseLocalEvent(first, new RequisitionsBuyMsg(category, index)
                {
                    Actor = user,
                    UiKey = RequisitionsUIKey.Key,
                });
            }

            Assert.That(Item(first, "RMCRocket84mm").Current, Is.EqualTo(4));
            Assert.That(Item(first, "CMPacketGrenadeHighExplosiveFilled").Current, Is.EqualTo(2));
            Assert.That(Item(first, "RMCWeaponLauncherDisposableFolded").Current, Is.EqualTo(1));
            Assert.That(Item(first, "RMCM85A1Case").Current, Is.EqualTo(1));
            Assert.That(State(enemy).ItemStock.Any(i => i.Prototype.Id is "RMCM2CCase" or "RMCRocket84mm" or
                "CMPacketGrenadeHighExplosiveFilled"), Is.False);
            Assert.That(State(first).ItemStock.Any(i => i.Prototype.Id is "MineDetector" or
                "RMCDropshipAttachmentAmmoRocketHarpoon" or "CMMagazineRifleM54C"), Is.False);

            Buy("AU14CrateM7SLAWMixedRocket");
            Buy("RMCCrateM2C");
            Assert.That(orders.Count, Is.EqualTo(2));
            Assert.That(Item(other, "RMCRocket84mm").Current, Is.EqualTo(2));
            Assert.That(Item(other, "RMCRocket84mm").SecondsUntilNextReplenish, Is.EqualTo(1800));
            Assert.That(Item(other, "RMCM2CCase").SecondsUntilNextReplenish, Is.EqualTo(7200));

            var balance = account.Balance;
            Buy("AU14CrateM7SLAWHERocket");
            Checkout(other, new("RMCRocket84mm", 1), new("RMCM2CCase", 1));
            Assert.That(account.Balance, Is.EqualTo(balance));
            Assert.That(orders.Count, Is.EqualTo(2));
            Assert.That(Item(first, "RMCRocket84mm").Current, Is.EqualTo(2));

            Checkout(other, new("RMCRocket84mm", 2), new("AU14Mk86Case", 1),
                new("RMCWeaponLauncherDisposableFolded", 1), new("CMPacketGrenadeHighExplosiveFilled", 2));
            Assert.That(account.Balance, Is.LessThan(balance));
            Assert.That(Item(first, "AU14Mk86Case").SecondsUntilNextReplenish, Is.EqualTo(7200));
            Assert.That(Item(first, "RMCWeaponLauncherDisposableFolded").SecondsUntilNextReplenish, Is.EqualTo(3600));
            Assert.That(Item(first, "CMPacketGrenadeHighExplosiveFilled").SecondsUntilNextReplenish, Is.EqualTo(1800));
            balance = account.Balance;
            system.ReapplyPlatoonCatalogs();
            Buy("RMCCrateGrenadesHighExplosive");
            Buy("CMUCrateMk86");
            Buy("AU14CrateM7SLAW");
            Assert.That(account.Balance, Is.EqualTo(balance));

            var stock = SComp<CMUGovforStockComponent>(computer.Account.Value).Stock;
            stock["RMCRocket84mm"].NextReplenish = SGameTiming.CurTime - TimeSpan.FromSeconds(1);
            system.Update(0f);
            Assert.That(Item(first, "RMCRocket84mm").Current, Is.EqualTo(4));
            Assert.That(Item(other, "RMCRocket84mm").Current, Is.EqualTo(4));
            Assert.That(Item(first, "AU14Mk86Case").Current, Is.Zero);
        });
    }

    [Test]
    public async Task LimitsCoverPlatoonAndVendorListings()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var console = SSpawnAtPosition("CMASRSConsoleGovfor", map.GridCoords);
            var computer = SComp<RequisitionsComputerComponent>(console);
            foreach (var id in new[] { "USCM", "LACN", "BEAR", "UPP", "WEYU", "CMBCIU", "HAZOPS", "VAIPO", "RMC", "ProdigySF" })
            {
                Server.System<PlatoonSpawnRuleSystem>().SelectedGovforPlatoon = SProtoMan.Index<PlatoonPrototype>(id);
                Server.System<RequisitionsSystem>().ChangeBudget(0, "govfor");
                var entries = computer.Categories.SelectMany(c => c.Entries).ToList();
                foreach (var entry in entries)
                {
                    if (entry.Crate.Id is "CMUCrateVehicleAmmoCupolaMixed" or "CMUCrateVehicleAmmoCupolaTracer" or
                        "CMUCrateVehicleAmmoCupolaMixed_UPP" or "CMUCrateVehicleAmmoCupolaTracer_UPP" or
                        "CMUCrateVehicleAmmoGrenadeLauncherMixed" or "RMCCrateVehicleAmmoRotaryCannon")
                    {
                        Assert.That(entry.StockReplenishDelay, Is.EqualTo(TimeSpan.FromHours(2)), $"{id} {entry.Crate}");
                        Assert.That(entry.MaxStock, Is.Positive);
                    }

                    if (entry.Crate.Id == "RMCCrateVehicleAmmoFrontalCannon")
                        Assert.That(entry.StockReplenishDelay, Is.EqualTo(TimeSpan.FromMinutes(5)));

                    var minutes = entry.Crate.Id switch
                    {
                        "RMCCrateM2C" or "RMCM2CCase" or "CMUCrateMk86" or "AU14Mk86Case" => 120,
                        "RMCCrateMagazineM2C" or "CMUCrateMk86MagazineFrag" or "CMUCrateMk86MagazineSmoke" or
                        "CMUCrateMk86MagazineHornet" or "CMUCrateManpad" or "CMUCrateATGM" or "AU14CrateHJRA12" => 60,
                        "CMUCrateATGMMissiles" or "CMUCrateEMBLRMixed" or "CMUCratePZXMixed" or
                        "RMCExplosiveBreachingCharge" or "CMUExplosiveAntitankMineM19" or "AU14Bangalore" or
                        "RMCBoxAGMF" or "RMCBoxClaymoreMineFilled" or "AU14BoxClaymoreMineIncendiaryFilled" => 30,
                        _ => 0,
                    };
                    if (minutes == 0)
                        continue;

                    Assert.That(entry.MaxStock, Is.EqualTo(1), $"{id} {entry.Crate}");
                    Assert.That(entry.StockReplenishDelay, Is.EqualTo(TimeSpan.FromMinutes(minutes)), $"{id} {entry.Crate}");
                }

                var explosives = computer.Categories.Where(c => c.Name == "Explosives").SelectMany(c => c.Entries);
                Assert.That(explosives, Is.Not.Empty, id);
                Assert.That(explosives.All(e => e.MaxStock == 1 && e.StockReplenishDelay == TimeSpan.FromMinutes(30)), Is.True, id);
            }
        });
    }
}
