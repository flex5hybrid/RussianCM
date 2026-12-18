using System.Linq;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._RMC14.Requisitions;

/// <summary>Stock belongs to the faction account, so replacing a console cannot refill it.</summary>
[RegisterComponent]
public sealed partial class CMUGovforStockComponent : Component
{
    internal readonly Dictionary<EntProtoId, RequisitionsSystem.ItemizedSource> Stock = new();
}

public sealed partial class RequisitionsSystem
{
    // The regular crates contain two or four kits. Sell one intact kit at the existing unit price.
    private void SplitGovforLauncherCrates(RequisitionsComputerComponent computer)
    {
        foreach (var entry in computer.Categories.SelectMany(category => category.Entries))
        {
            // BEAR's vendor lists the same kit in a different state from its crate.
            if (entry.Crate.Id == "RuMCWeaponLauncherDisposableTermobaric")
            {
                entry.Crate = "RuMCWeaponLauncherDisposableTermobaricFolded";
                entry.Name = _prototypeManager.Index(entry.Crate).Name;
                continue;
            }

            if (entry.Crate.Id is not ("RMCCrateM85A1" or "AU14CrateM5A1SLAW" or "RuMCCrateRPG_36" or
                "RuMCCrateRPG_36_T" or "RuMCCrateRPO_Pchela") ||
                !TryGetDeterministicManifest(entry, out var manifest) || manifest.Count != 1)
                continue;

            var (item, amount) = manifest.Single();
            entry.Crate = item;
            entry.CMUFactionVendorItem = true;
            entry.Cost = Math.Max(1, (int) Math.Round((double) entry.Cost / amount, MidpointRounding.AwayFromZero));
            entry.Name = _prototypeManager.Index(item).Name;
        }
    }

    private static int GovforRestockMinutes(string category, EntProtoId item)
    {
        var id = item.Id;
        if (id is "RMCM2CCase" or "AU14Mk86Case")
            return 120;

        if (id is "RMCMagazineM2C" or "AU14MagazineMk86Frag" or "AU14MagazineMk86Smoke" or "AU14MagazineMk86Hornet" or
            "RMCM85A1Case" or "CMULACNAttachmentUnderbarrelGrenadeLauncher" or "CMUATGMCase" or
            "CMUFighterManpad" or "CMUBackpackManpadFilled" or "RMCMortarEquipmentCase" or
            "AU14MortarEquipmentCaseRMC" or "AU14BackpackMortarFilled" ||
            id.StartsWith("RMCWeaponLauncher", StringComparison.Ordinal) ||
            id.StartsWith("RuMCWeaponLauncher", StringComparison.Ordinal) ||
            id.StartsWith("AU14WeaponLauncher", StringComparison.Ordinal) ||
            id.StartsWith("CMUWeaponLauncher", StringComparison.Ordinal))
            return 60;

        if (category is "Explosives" or "Mortar" ||
            id is "CMUATGMMissileBagFilled" or "AU14Bangalore" or "CMUExplosiveAntitankMineM19" or
                "RMCExplosivePlastic" or "RMCExplosiveBreachingCharge" or "RMCBoxClaymoreMineFilled" or
                "AU14BoxClaymoreMineIncendiaryFilled" or "RMCBoxShotgunHDSG" or "AU14BoxHEDPUPP" or "AU14BoxHIDPUPP" ||
            id.Contains("PacketGrenade", StringComparison.Ordinal) ||
            id.Contains("Packet20MMGrenade", StringComparison.Ordinal) ||
            id.StartsWith("CMUBoxGrenade", StringComparison.Ordinal) ||
            id.StartsWith("RMCBoxAGM", StringComparison.Ordinal) ||
            id.StartsWith("RMCRocket", StringComparison.Ordinal) ||
            id.StartsWith("RuMCRocket", StringComparison.Ordinal) ||
            id.StartsWith("CMURocket", StringComparison.Ordinal))
            return 30;

        return 0;
    }

    // A mixed crate, a vendor row and a specialist row can all offer the same item.
    // Keep the order manifests for delivery and pricing, but count only the largest single bundle.
    private void BindGovforStock(Entity<RequisitionsComputerComponent> computer, ItemizedCatalogRuntime runtime)
    {
        if (computer.Comp.Faction != "govfor" || computer.Comp.Account is not { } account)
            return;

        var stock = EnsureComp<CMUGovforStockComponent>(account).Stock;
        foreach (var (item, keys) in runtime.SourcesByItem)
        {
            var minutes = keys.Max(key => GovforRestockMinutes(computer.Comp.Categories[key.Category].Name, item));
            if (minutes == 0)
                continue;

            var delay = TimeSpan.FromMinutes(minutes);
            var amount = keys.Max(key => runtime.Sources[key].Manifest[item]);
            if (!stock.TryGetValue(item, out var pool))
            {
                var entry = new RequisitionsEntry { Crate = item, MaxStock = 1, StockReplenishDelay = delay };
                pool = new ItemizedSource(entry, new() { [item] = amount }, _timing.CurTime);
                stock.Add(item, pool);
            }

            foreach (var key in keys)
            {
                var source = runtime.Sources[key];
                var entry = source.Entry;
                if (source.SharedStock == null || delay > entry.StockReplenishDelay)
                    entry.StockReplenishDelay = delay;
                entry.StartingStock = entry.MaxStock = entry.StockReplenishAmount = 1;
                source.SharedStock = stock;
            }

            // The itemized browser and checkout need exactly one reference to this pool.
            runtime.LimitedSources.Add(pool);
            keys.RemoveRange(1, keys.Count - 1);
        }
    }

    private static RequisitionsStockInfo GetGovforBundleStock(
        ItemizedSource source, (int Category, int Order) key, TimeSpan time)
    {
        var current = 1;
        var seconds = 0;
        foreach (var (item, required) in source.Manifest)
        {
            var stock = source.StockFor(item);
            if (stock.Unlimited || stock.Current[item] >= required)
                continue;

            current = 0;
            seconds = Math.Max(seconds, SecondsUntilReplenish(stock, time));
        }

        return new RequisitionsStockInfo(key.Category, key.Order, current, 1, seconds);
    }
}
